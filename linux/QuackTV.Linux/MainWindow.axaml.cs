using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using QuackTV.Core;
using QuackTV.Core.Epg;
using QuackTV.Core.Localization;
using QuackTV.Core.Logging;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;
using QuackTV.Core.Storage;
using QuackTV.Core.ViewModels;
using QuackTV.Core.Net;
using System.Diagnostics;

namespace QuackTV.Linux;

public sealed partial class MainWindow : Window
{
    private readonly PlayerViewModel _player;
    private readonly LibraryViewModel _library;
    private readonly AppSettings _settings;
    private readonly AppPaths _paths;
    private Task _resumeWrites = Task.CompletedTask;
    private GridLength _libraryWidth;
    private bool _fullscreen, _mini, _showingProgress;
    private (Size Size, PixelPoint Position, WindowState State, GridLength Library) _beforeMini;

    public MainWindow(Library library, PlaylistService playlists, EpgService epg, AppSettings settings, AppPaths paths, string? openOnStart)
    {
        InitializeComponent();
        (_settings, _paths) = (settings, paths);
        _player = new PlayerViewModel(() => Video.Window, settings, ToggleFullscreen, ToggleMiniPlayer);
        var model = _library = new LibraryViewModel(library, playlists, epg, _player.Play);
        model.PreferredPlaylist = _settings.LastPlaylist;
        DataContext = model;
        model.Announce = _player.Announce;
        _player.AddPlaylistFile = path => _ = model.OpenPlaylistFileAsync(path);
        _player.ResumeAt = library.ResumeAt;
        _player.PlayLastChannel = () => _ = model.PlayLastChannelAsync();
        // Off the UI thread (a write waits while an import holds the database), in order, and finished before exit.
        _player.SaveResume = (url, position, duration) =>
            _resumeWrites = _resumeWrites.ContinueWith(_ => library.SaveResume(url, position, duration), TaskScheduler.Default);

        RestoreWindow();
        WirePlayer();
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LibraryViewModel.Section)) ShowSection();
            if (e.PropertyName == nameof(LibraryViewModel.SelectedChannel) && model.SelectedChannel is { } row && !model.ShowGrid) ChannelList.ScrollIntoView(row);
            if (e.PropertyName is nameof(LibraryViewModel.SeriesView) or nameof(LibraryViewModel.PosterGrid)) ShowVodChoices();
            if (e.PropertyName == nameof(LibraryViewModel.ShowGrid)) ShowLayout();
            if (e.PropertyName == nameof(LibraryViewModel.PosterGrid)) settings.PosterGrid = model.PosterGrid; // saved on exit
            // A reload or a resize rebuilds the rows: stay where the user was.
            if (e.PropertyName == nameof(LibraryViewModel.PosterRows) && model.SelectedChannel is { } kept)
                Dispatcher.UIThread.Post(() => ScrollToPoster(kept), DispatcherPriority.Background);
        };
        model.Reminders.Due += ShowReminder;
        (model.PosterGrid, model.PosterImages) = (settings.PosterGrid, settings.ShowLogos);
        ShowSection();
        ShowVodChoices();
        ShowLayout();
        WirePosters();

        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        ChannelList.DoubleTapped += (_, e) =>
        {
            if (RowUnder(e.Source) is { } row) model.Play(row);
        };
        ChannelList.ContextRequested += (_, e) => ChannelMenu(e);
        FilterList.ContextRequested += (_, e) => FilterMenu(e);
        // Over the video window: the events arrive on the area around it.
        Screen.DoubleTapped += (_, _) => ToggleFullscreen();
        Screen.PointerWheelChanged += (_, e) => _player.Volume += Math.Sign(e.Delta.Y) * 5;

        Opened += async (_, _) =>
        {
            await model.StartAsync();
            if (openOnStart is not null) _player.OpenAddress(openOnStart);
            else if (_settings.PlayLastOnStart) model.PlayLastWatched();
            if (_settings.StartFullscreen) ToggleFullscreen();
            await OfferUpdateAsync();
        };
    }

    private async Task OfferUpdateAsync()
    {
        if (await UpdateCheck.RunAsync(_settings, "desktop-v", typeof(App).Assembly.GetName().Version!) is not { } newer) return;
        var ask = new PromptDialog(L.T("New version"), L.F("QuackTV {0} is available. Open the download page?", newer));
        if (await ask.ShowDialog<string?>(this) is null) return;
        try
        {
            using var opened = Process.Start(new ProcessStartInfo(UpdateCheck.Page) { UseShellExecute = true }); // xdg-open
        }
        catch (System.ComponentModel.Win32Exception ex) // no browser to hand it to
        {
            Log.Warn($"could not open the download page: {ex.Message}");
        }
    }

    // The player is shared with the Windows app; its state is copied to the controls here.
    private void WirePlayer()
    {
        PlayButton.Command = _player.PlayPause;
        StopButton.Command = _player.Stop;
        MuteButton.Command = _player.Mute;
        OpenButton.Command = _player.Open;
        Layout.SizeChanged += (_, _) => FitToWidth();
        Bar.SizeChanged += (_, _) => FitToWidth();
        FullscreenButton.Command = _player.Fullscreen;
        MiniButton.Command = _player.MiniPlayer;
        PlayAddressButton.Click += (_, _) => PlayTypedAddress();
        VolumeSlider.Value = _player.Volume;
        VolumeSlider.ValueChanged += (_, e) => _player.Volume = e.NewValue;
        SeekSlider.ValueChanged += (_, e) =>
        {
            if (!_showingProgress) _player.Position = e.NewValue;
        };
        SeekSlider.AddHandler(PointerPressedEvent, (_, _) => _player.Scrubbing = true, RoutingStrategies.Tunnel);
        SeekSlider.AddHandler(PointerReleasedEvent, (_, _) => _player.Scrubbing = false, RoutingStrategies.Tunnel);
        _player.PropertyChanged += (_, _) => ShowPlayer();
        ShowPlayer();
    }

    private void ShowPlayer()
    {
        PlayGlyph.Data = Shape(_player.ShowPause ? "PauseIcon" : "PlayIcon");
        MuteGlyph.Data = Shape(_player.Muted ? "MutedIcon" : "SoundIcon");
        TitleText.Text = _player.Title;
        StatusText.Text = _player.Status;
        DecoderText.Text = _player.Decoder;
        _showingProgress = true;
        SeekRow.IsVisible = _player.CanSeek;
        SeekSlider.Maximum = Math.Max(1, _player.Duration);
        SeekSlider.Value = _player.Position;
        TimeText.Text = _player.TimeText;
        VolumeSlider.Value = _player.Volume;
        _showingProgress = false;
        Video.IsVisible = !_player.HasNotice;
        Notice.IsVisible = _player.HasNotice;
        NoticeTitle.Text = _player.NoticeTitle;
    }

    private static Geometry? Shape(string name) =>
        Application.Current!.TryGetResource(name, null, out var value) ? value as Geometry : null;

    private void ShowSection()
    {
        (_library.Section switch
        {
            Section.Live => LiveTab,
            Section.Vod => VodTab,
            Section.Radio => RadioTab,
            _ => AllTab,
        }).IsChecked = true;
        VodBar.IsVisible = _library.Section == Section.Vod;
    }

    private void ShowVodChoices()
    {
        (_library.SeriesView ? SeriesTab : FilmsTab).IsChecked = true;
        (_library.PosterGrid ? GridTab : ListTab).IsChecked = true;
    }

    private void ShowLayout()
    {
        PosterList.IsVisible = _library.ShowGrid;
        ChannelList.IsVisible = !_library.ShowGrid;
    }

    private void OnVodPart(object? sender, RoutedEventArgs e) => _library.SeriesView = sender == SeriesTab;

    private void OnVodLayout(object? sender, RoutedEventArgs e) => _library.PosterGrid = sender == GridTab;

    private void WirePosters()
    {
        // 116: a poster and its margins; 18: the scroll bar.
        ListArea.SizeChanged += (_, e) =>
        {
            if (e.NewSize.Width > 0) _library.PosterColumns = (int)((e.NewSize.Width - 18) / 116);
        };
        PosterList.AddHandler(GotFocusEvent, (_, e) =>
        {
            if (PosterUnder(e.Source) is { } row) _library.SelectedChannel = row;
        });
        PosterList.AddHandler(DoubleTappedEvent, (_, e) =>
        {
            if (PosterUnder(e.Source) is { } row) _ = OpenAsync(row);
        }, handledEventsToo: true);
        PosterList.ContextRequested += (_, e) => ChannelMenu(e);
    }

    private static ChannelRow? PosterUnder(object? source) =>
        (source as Visual)?.FindAncestorOfType<Button>(includeSelf: true)?.DataContext as ChannelRow;

    private void OnPosterClick(object? sender, RoutedEventArgs e) => _library.SelectedChannel = PosterUnder(sender);

    /// <summary>Plays, or opens a show or season and puts the keyboard inside it.</summary>
    private async Task OpenAsync(ChannelRow row)
    {
        _library.Play(row);
        if (!row.IsFolder) return;
        await _library.Loading;
        FocusSelected();
    }

    private async void OnBack(object? sender, RoutedEventArgs e) => await BackAsync();

    private async Task BackAsync()
    {
        await _library.BackAsync();
        FocusSelected();
    }

    private void FocusSelected()
    {
        if (_library.Channels.Count == 0)
        {
            BackButton.Focus(NavigationMethod.Directional);
            return;
        }
        var row = _library.SelectedChannel is { } chosen && _library.Channels.Contains(chosen) ? chosen : _library.Channels[0];
        _library.SelectedChannel = row;
        if (_library.ShowGrid)
        {
            FocusPoster(row);
            return;
        }
        ChannelList.ScrollIntoView(row);
        UpdateLayout();
        ChannelList.ContainerFromItem(row)?.Focus(NavigationMethod.Directional);
    }

    private int ScrollToPoster(ChannelRow row)
    {
        var rows = _library.PosterRows;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i].Contains(row))
            {
                UpdateLayout();
                PosterList.ScrollIntoView(i);
                UpdateLayout();
                return i;
            }
        return -1;
    }

    private void FocusPoster(ChannelRow row)
    {
        if (ScrollToPoster(row) is var line and >= 0 && PosterList.ContainerFromIndex(line) is { } container)
            container.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.DataContext == row)?.Focus(NavigationMethod.Directional);
    }

    /// <summary>Keys the grid and the series lists use, before the window's own shortcuts see them.</summary>
    private bool OnLibraryKey(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None
            || FocusManager?.GetFocusedElement() is not Control { DataContext: ChannelRow row } control) return false;
        if (control is ListBoxItem)
        {
            if (e.Key != Key.Back || !_library.CanGoBack) return false;
            _ = BackAsync();
            return true;
        }
        if (control is not Button || !PosterList.IsVisualAncestorOf(control)) return false;
        (int, int)? move = e.Key switch
        {
            Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1),
            Key.PageUp => (0, -3), Key.PageDown => (0, 3), Key.Home => (-1_000_000, 0), Key.End => (1_000_000, 0),
            _ => null,
        };
        if (move is var (across, down))
        {
            if (_library.MoveInGrid(across, down) is { } next) FocusPoster(next);
        }
        else if (e.Key == Key.Enter) _ = OpenAsync(row);
        else if (e.Key != Key.Back) return false;
        return true;
    }

    private void OnSection(object? sender, RoutedEventArgs e) =>
        _library.Section = sender == LiveTab ? Section.Live : sender == VodTab ? Section.Vod : sender == RadioTab ? Section.Radio : Section.All;

    private TimelineWindow? _timeline;
    private IReadOnlyList<ChannelRow>? _timelineChannels;

    private void OnTimeline(object? sender, RoutedEventArgs e) => ShowTimeline();

    private void ShowTimeline()
    {
        if (_timeline is not null && _timelineChannels == _library.Channels)
        {
            _timeline.Activate();
            return;
        }
        _timeline?.Close(); // the list has changed since it was opened
        if (_library.CreateTimeline() is not { } timeline) return;

        // The guide shows one playlist's data as it was. Switching, reloading or a new guide makes it wrong
        // (history would be written to the wrong playlist), so it closes.
        var opened = _library.SelectedPlaylist!;
        var window = new TimelineWindow(timeline, _library.SelectedChannel);
        void CloseWhenOutdated(object? sender, PropertyChangedEventArgs e)
        {
            var now = _library.SelectedPlaylist;
            if (now?.Id != opened.Id || now.Refreshed != opened.Refreshed || now.EpgUpdated != opened.EpgUpdated) window.Close();
        }
        _library.PropertyChanged += CloseWhenOutdated;
        window.Closed += (_, _) =>
        {
            _library.PropertyChanged -= CloseWhenOutdated;
            if (_timeline == window) _timeline = null;
        };
        (_timeline, _timelineChannels) = (window, _library.Channels);
        window.Show(this);
    }

    private void OnSettings(object? sender, RoutedEventArgs e) => _ = ShowSettings();

    private async void OnReminders(object? sender, RoutedEventArgs e) => await new RemindersWindow(_library.Reminders).ShowDialog(this);

    // Owned by this window and on top, so it is seen over fullscreen video and the mini player.
    private void ShowReminder(Reminder reminder)
    {
        var active = IsActive;
        var dialog = new ReminderDialog(L.F("{0} starts now on {1}", reminder.Title, reminder.Channel), () => _ = _library.WatchAsync(reminder))
        {
            ShowActivated = active,
        };
        dialog.Show(this);
        if (!active) ReminderDialog.DemandAttention(this);
    }

    private async Task ShowSettings()
    {
        if (!await new SettingsWindow(_settings, _paths, _player, _library).ShowDialog<bool>(this)) return;
        Logo.Cache = _settings.ShowLogos ? _paths.Logos : null;
        Topmost = _settings.AlwaysOnTop;
        _player.ApplySettings();
        _ = _library.ApplySettingsAsync(_settings);
        SaveSettingsFile();
    }

    private void SaveSettingsFile()
    {
        _settings.LastPlaylist = _library.SelectedPlaylist?.Id;
        try
        {
            _settings.Save(_paths.SettingsFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"could not save the settings: {ex.Message}");
            _player.Announce(L.F("Could not save the settings: {0}", ex.Message));
        }
    }

    private async void OnAdd(object? sender, RoutedEventArgs e)
    {
        if (await new PlaylistDialog(null).ShowDialog<PlaylistInput?>(this) is { } p)
            await _library.SaveAsync(null, p.Name, p.Source, p.RefreshHours, p.EpgAddress, p.EpgHours);
    }

    private async void OnEdit(object? sender, RoutedEventArgs e)
    {
        if (_library.SelectedPlaylist is not { } playlist) return;
        if (await new PlaylistDialog(playlist).ShowDialog<PlaylistInput?>(this) is { } p)
            await _library.SaveAsync(playlist.Id, p.Name, p.Source, p.RefreshHours, p.EpgAddress, p.EpgHours);
    }

    private async void OnRefresh(object? sender, RoutedEventArgs e)
    {
        if (_library.SelectedPlaylist is { } playlist) await _library.RefreshAsync(playlist.Id);
    }

    private async void OnUpdateGuide(object? sender, RoutedEventArgs e)
    {
        if (_library.SelectedPlaylist is { } playlist) await _library.UpdateGuideAsync(playlist.Id, force: true);
    }

    private async void OnRemove(object? sender, RoutedEventArgs e)
    {
        if (_library.SelectedPlaylist is not { } playlist) return;
        var question = L.F("Remove \"{0}\" with its favourites and history?", playlist.Name);
        if (await new PromptDialog(L.T("Remove playlist"), question).ShowDialog<string?>(this) is not null)
            await _library.RemoveAsync(playlist);
    }

    private static ChannelRow? RowUnder(object? source) =>
        (source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as ChannelRow;

    private static (string, ChannelKind)[] Kinds => [(L.T("Live TV"), ChannelKind.Live), (L.T("VOD"), ChannelKind.Vod), (L.T("Radio"), ChannelKind.Radio)];

    private void ChannelMenu(ContextRequestedEventArgs e)
    {
        if ((PosterUnder(e.Source) ?? RowUnder(e.Source) ?? _library.SelectedChannel) is not { } row) return;
        _library.SelectedChannel = row;
        var owner = _library.ShowGrid ? PosterList : ChannelList;
        if (row.IsFolder)
        {
            var choices = new List<object> { Item(L.T("Open"), () => _ = OpenAsync(row)) };
            if (row.CanMark)
            {
                choices.Add(Item(row.Favourite ? L.T("Remove from favourites") : L.T("Add to favourites"), () => _ = _library.ToggleFavouriteAsync(row)));
                choices.Add(Item(row.Hidden ? L.T("Unhide channel") : L.T("Hide channel"), () => _ = _library.ToggleHiddenAsync(row)));
            }
            Open(owner, choices);
            e.Handled = true;
            return;
        }
        var items = new List<object>
        {
            Item(L.T("Play"), () => _library.Play(row)),
            Item(row.Favourite ? L.T("Remove from favourites") : L.T("Add to favourites"), () => _ = _library.ToggleFavouriteAsync(row)),
            Item(row.Hidden ? L.T("Unhide channel") : L.T("Hide channel"), () => _ = _library.ToggleHiddenAsync(row)),
        };
        if (_library.ShowingFavourites)
        {
            items.Add(Item(L.T("Move up"), () => _ = _library.MoveFavouriteAsync(row, -1)));
            items.Add(Item(L.T("Move down"), () => _ = _library.MoveFavouriteAsync(row, 1)));
        }
        if (row.Group.Length > 0 && _library.IsGroupHidden(row.Group))
            items.Add(Item(L.F("Unhide group \"{0}\"", row.Group), () => _ = _library.SetGroupHiddenAsync(row.Group, false)));
        items.Add(Item(L.T("Choose guide channel…"), () => ChooseGuideChannel(row)));
        items.Add(new Separator());
        items.Add(Item(L.T("Move to category…"), () => MoveToCategory(row)));
        foreach (var (label, kind) in Kinds)
            if (kind != row.Kind) items.Add(Item(L.F("Move to {0}", label), () => _ = _library.SetChannelKindAsync(row, kind)));
        items.Add(Item(L.T("Undo changes to this channel"), () => _ = _library.ResetChannelAsync(row)));
        Open(owner, items);
        e.Handled = true;
    }

    private void FilterMenu(ContextRequestedEventArgs e)
    {
        var item = (e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as FilterItem ?? _library.SelectedFilter;
        if (item?.Filter is not { Kind: FilterKind.Group, Group: { } group }) return;
        var items = new List<object>
        {
            Item(L.F("Hide category \"{0}\"", group), () => _ = _library.SetGroupHiddenAsync(group, true)),
            Item(L.T("Rename…"), () => Rename(group)),
        };
        foreach (var (label, kind) in Kinds)
            if ((int)_library.Section - 1 != (int)kind) items.Add(Item(L.F("Move to {0}", label), () => _ = _library.SetGroupsKindAsync([group], kind)));
        Open(FilterList, items);
        e.Handled = true;
    }

    private async void ChooseGuideChannel(ChannelRow row)
    {
        var dialog = new EpgMapDialog(row.Name, _library.GuideChannels());
        if (await dialog.ShowDialog<GuideChoice?>(this) is { } choice) await _library.SetMappingAsync(row, choice.XmltvId);
    }

    private async void OnEditCategories(object? sender, RoutedEventArgs e)
    {
        if (_library.SelectedPlaylist is not null) await new CategoryDialog(_library).ShowDialog(this);
    }

    /// <summary>A small window with just the video and controls, kept above other windows.</summary>
    private void ToggleMiniPlayer()
    {
        if (_fullscreen) ToggleFullscreen();
        _mini = !_mini;
        var columns = Layout.ColumnDefinitions;
        LibraryView.IsVisible = Splitter.IsVisible = AddressRow.IsVisible = GuideView.IsVisible = !_mini;
        DecoderText.IsVisible = OpenButton.IsVisible = !_mini;
        VolumeSlider.Width = _mini ? 60 : 110;
        if (_mini)
        {
            _beforeMini = (new Size(Width, Height), Position, WindowState, columns[0].Width);
            WindowState = WindowState.Normal;
            columns[0].Width = new GridLength(0);
            columns[1].Width = new GridLength(0);
            (MinWidth, MinHeight) = (420, 280);
            (Width, Height) = (480, 332);
            if (Screens.ScreenFromWindow(this) is { } screen)
            {
                var area = screen.WorkingArea;
                // The extra 40 is the title bar, which Height does not include.
                Position = new PixelPoint(area.Right - (int)(496 * screen.Scaling), area.Bottom - (int)(388 * screen.Scaling));
            }
            Topmost = true;
        }
        else
        {
            columns[0].Width = _beforeMini.Library;
            columns[1].Width = new GridLength(4);
            (MinWidth, MinHeight) = (640, 450);
            (Width, Height) = (_beforeMini.Size.Width, _beforeMini.Size.Height);
            Position = _beforeMini.Position;
            WindowState = _beforeMini.State;
            Topmost = _settings.AlwaysOnTop;
        }
    }

    private async void Rename(string group)
    {
        var prompt = new PromptDialog(L.T("Rename category"), L.F("New name for \"{0}\"", group), group);
        if (await prompt.ShowDialog<string?>(this) is { Length: > 0 } name) await _library.RenameGroupAsync(group, name);
    }

    private async void MoveToCategory(ChannelRow row)
    {
        var prompt = new PromptDialog(L.T("Move to category"), L.F("Category for \"{0}\" (choose one or type a new name)", row.Name), row.Group,
            _library.AllGroups().Select(g => g.Name).ToList());
        if (await prompt.ShowDialog<string?>(this) is { Length: > 0 } name) await _library.MoveChannelAsync(row, name);
    }

    // A TextBlock header: names come from playlists and streams, and "_" must not become an access key.
    private static MenuItem Item(string header, Action action, bool chosen = false)
    {
        var item = new MenuItem { Header = new TextBlock { Text = header } };
        if (chosen) item.Icon = new TextBlock { Text = "•" };
        item.Click += (_, _) => action();
        return item;
    }

    private static void Open(Control owner, IEnumerable<object> items)
    {
        var menu = new ContextMenu { ItemsSource = items.ToList() };
        menu.Open(owner);
    }

    private void OnOptions(object? sender, RoutedEventArgs e)
    {
        var tracks = _player.Tracks;
        var audio = tracks.Where(t => t.Type == "audio")
            .Select(t => (object)Item(t.Label, () => _player.SelectTrack("audio", t.Id), t.Selected)).ToList();

        var subtitles = new List<object> { Item(L.T("Off"), () => _player.SelectTrack("sub", null), !tracks.Any(t => t.Type == "sub" && t.Selected)) };
        subtitles.AddRange(tracks.Where(t => t.Type == "sub").Select(t => Item(t.Label, () => _player.SelectTrack("sub", t.Id), t.Selected)));
        subtitles.Add(new Separator());
        subtitles.Add(Item(L.T("Load from file…"), _player.LoadSubtitle));

        var picture = new[]
        {
            (L.T("Original shape"), Aspect.Auto), ("16:9", Aspect.Wide16By9), ("4:3", Aspect.Standard4By3),
            ("21:9", Aspect.Cinema21By9), (L.T("Stretch to window"), Aspect.Stretch), (L.T("Zoom to fill"), Aspect.Fill),
        }.Select(p => (object)Item(p.Item1, () => _player.Aspect = p.Item2, _player.Aspect == p.Item2)).ToList();

        var speed = new[] { 0.5, 0.75, 1, 1.25, 1.5, 2 }
            .Select(v => (object)Item($"{v}×", () => _player.Speed = v, _player.Speed == v)).ToList();
        var buffer = new[] { 0, 2, 5, 10 }
            .Select(s => (object)Item(s == 0 ? L.T("Automatic") : L.F("{0} seconds", s), () => _player.BufferSeconds = s, _player.BufferSeconds == s)).ToList();

        var sleep = new[] { 0, 30, 60, 90 }
            .Select(m => (object)Item(m == 0 ? L.T("Off") : L.F("{0} minutes", m), () => _player.SleepMinutes = m, _player.SleepMinutes == m)).ToList();
        if (_player.SleepMinutesLeft > 0) sleep.Insert(0, new MenuItem { Header = L.F("{0} minutes left", _player.SleepMinutesLeft), IsEnabled = false });

        var items = new List<object>
        {
            Item(L.T("Last channel"), () => _player.PlayLastChannel?.Invoke()),
            new MenuItem { Header = L.T("Audio track"), ItemsSource = audio, IsEnabled = audio.Count > 0 },
            new MenuItem { Header = L.T("Subtitles"), ItemsSource = subtitles },
            new MenuItem { Header = L.T("Picture"), ItemsSource = picture },
        };
        if (_player.CanSeek) items.Add(Item(L.T("Start from the beginning"), _player.StartOver));
        items.Add(new MenuItem { Header = L.T("Speed"), ItemsSource = speed, IsEnabled = _player.CanChangeSpeed });
        items.Add(new MenuItem { Header = L.T("Network buffer"), ItemsSource = buffer });
        items.Add(new MenuItem { Header = L.T("Sleep timer"), ItemsSource = sleep });
        items.Add(Item(L.T("Playback statistics"), () => _player.ShowStats = !_player.ShowStats, _player.ShowStats));
        var properties = Item(L.T("Stream properties"), async () =>
            await new PromptDialog(L.T("Stream properties"), _player.StreamProperties()).ShowDialog<string?>(this));
        properties.IsEnabled = _player.CanShowProperties;
        items.Add(properties);
        Open((Control)sender!, items);
    }

    private void PlayTypedAddress()
    {
        _player.Address = AddressBox.Text ?? "";
        _player.PlayAddress.Execute(null);
    }

    // The control bar stays: it is beside the video, where it can always be drawn.
    private void ToggleFullscreen()
    {
        if (_mini) ToggleMiniPlayer();
        _fullscreen = !_fullscreen;
        var columns = Layout.ColumnDefinitions;
        if (_fullscreen) _libraryWidth = columns[0].Width;
        LibraryView.IsVisible = Splitter.IsVisible = AddressRow.IsVisible = GuideView.IsVisible = !_fullscreen;
        columns[0].Width = _fullscreen ? new GridLength(0) : _libraryWidth;
        columns[1].Width = new GridLength(_fullscreen ? 0 : 4);
        WindowState = _fullscreen ? WindowState.FullScreen : WindowState.Normal;
    }

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (OnLibraryKey(e))
        {
            e.Handled = true;
            return;
        }
        var focused = FocusManager?.GetFocusedElement();
        var typing = focused is TextBox;
        var control = e.KeyModifiers == KeyModifiers.Control;
        var plain = e.KeyModifiers == KeyModifiers.None;

        if (e.Key == Key.Enter && (focused == SearchBox || RowUnder(focused) is not null))
        {
            if ((_library.SelectedChannel ?? _library.Channels.FirstOrDefault()) is { } row) _ = OpenAsync(row);
        }
        else if (e.Key == Key.Enter && focused == AddressBox) PlayTypedAddress();
        else if (e.Key == Key.F11 || e.Key == Key.Escape && _fullscreen) ToggleFullscreen();
        else if (e.Key == Key.F && control && !_fullscreen) { SearchBox.Focus(); SearchBox.SelectAll(); }
        else if (e.Key == Key.OemComma && control && !_fullscreen) _ = ShowSettings();
        else if (e.Key == Key.G && control && !_fullscreen) ShowTimeline();
        else if (typing) return;
        else if (e.Key is Key.Left or Key.Right && _player.CanSeek && plain && focused is not (Slider or ComboBox or RadioButton))
            _player.Skip(e.Key == Key.Right ? 10 : -10);
        else if (e.Key == Key.Home && _player.CanSeek && focused is not (ListBoxItem or Slider)) _player.StartOver();
        else if (e.Key == Key.M && control) ToggleMiniPlayer();
        else if (e.Key == Key.T && control) Topmost = _settings.AlwaysOnTop = !_settings.AlwaysOnTop;
        else if (e.Key == Key.D && control && _library.SelectedChannel is { } favourite) _ = _library.ToggleFavouriteAsync(favourite);
        else if (e.Key == Key.O && control) _player.Open.Execute(null);
        else if (!plain) return;
        else if (e.Key == Key.Space && focused is not Button) _player.PlayPause.Execute(null);
        else if (e.Key == Key.S) _player.Stop.Execute(null);
        else if (e.Key == Key.M) _player.Mute.Execute(null);
        else if (e.Key == Key.L) _player.PlayLastChannel?.Invoke();
        else if (e.Key == Key.F) ToggleFullscreen();
        else if (e.Key == Key.Escape && _mini) ToggleMiniPlayer();
        else if (e.Key is Key.Up or Key.Down && focused is not (ListBoxItem or Slider or ComboBox)) _library.Zap(e.Key == Key.Down ? 1 : -1);
        else if (e.Key is Key.PageUp or Key.PageDown && focused is not ListBoxItem) _library.Zap(e.Key == Key.PageDown ? 1 : -1);
        else if (e.Key is >= Key.D0 and <= Key.D9) _player.Announce(L.F("Channel {0}…", _library.TypeDigit(e.Key - Key.D0)));
        else if (e.Key is >= Key.NumPad0 and <= Key.NumPad9) _player.Announce(L.F("Channel {0}…", _library.TypeDigit(e.Key - Key.NumPad0)));
        else if (e.Key is Key.Add or Key.OemPlus) _player.Volume += 5;
        else if (e.Key is Key.Subtract or Key.OemMinus) _player.Volume -= 5;
        else return;

        e.Handled = true;
    }

    // A narrow window (half a screen) takes room from the list and puts the buttons on their own row.
    private void FitToWidth()
    {
        var narrow = !_mini && Bar.Bounds.Width < 720;
        DockPanel.SetDock(Actions, narrow && Bar.Bounds.Width < 460 ? Dock.Bottom : Dock.Right);
        DockPanel.SetDock(Info, Dock.Top);
        // Docking order decides: right after the seek row it is a row of its own, last it fills the middle.
        var at = narrow ? 1 : Bar.Children.Count - 1;
        if (Bar.Children.IndexOf(Info) != at)
        {
            Bar.Children.Remove(Info);
            Bar.Children.Insert(at, Info);
        }
        if (_mini || _fullscreen || Layout.Bounds.Width <= 0) return;
        var column = Layout.ColumnDefinitions[0];
        var current = column.Width.Value;
        if (_wantedLibrary is not null && current != _fittedLibrary) _wantedLibrary = null; // the user moved the splitter
        var goal = _wantedLibrary ?? current;
        var next = Math.Min(goal, Math.Max(300, Layout.Bounds.Width - 324));
        _wantedLibrary = next < goal ? goal : null; // comes back when the window is wide again
        _fittedLibrary = next;
        if (next != current) column.Width = new GridLength(next);
    }

    private double? _wantedLibrary;
    private double _fittedLibrary;

    private void RestoreWindow()
    {
        Topmost = _settings.AlwaysOnTop;
        if (_settings.LibraryWidth is { } library) Layout.ColumnDefinitions[0].Width = new GridLength(Math.Clamp(library, 300, 1200));
        if (_settings is { WindowWidth: { } width, WindowHeight: { } height }) (Width, Height) = (width, height);
        if (_settings.Maximized) WindowState = WindowState.Maximized;
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (_fullscreen) ToggleFullscreen();
        if (_mini) ToggleMiniPlayer(); // remember the full-size window
        _settings.Maximized = WindowState == WindowState.Maximized;
        if (!_settings.Maximized) (_settings.WindowWidth, _settings.WindowHeight) = (Width, Height);
        _settings.LibraryWidth = _wantedLibrary ?? Layout.ColumnDefinitions[0].ActualWidth;
        SaveSettingsFile();
        // While the video window still exists: leaving it to later crashes the process on exit.
        _player.Dispose();
        _resumeWrites.Wait(TimeSpan.FromSeconds(3));
        base.OnClosing(e);
    }
}
