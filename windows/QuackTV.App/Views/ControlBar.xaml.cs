using QuackTV.Core.Localization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using QuackTV.Core.ViewModels;

namespace QuackTV.App.Views;

public partial class ControlBar : UserControl
{
    public ControlBar() => InitializeComponent();

    /// <summary>True while the options menu is showing, so the overlay does not hide under it.</summary>
    public bool MenuOpen { get; private set; }

    private bool _compact;

    // Below this the title and status would have no room beside the buttons.
    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        Reflow();
    }

    private void Reflow()
    {
        var narrow = !_compact && ActualWidth < 720;
        DockPanel.SetDock(Actions, narrow && ActualWidth < 460 ? Dock.Bottom : Dock.Right);
        DockPanel.SetDock(Info, Dock.Top);
        // Docking order decides: right after the seek row it is a row of its own, last it fills the middle.
        var at = narrow ? 1 : Root.Children.Count - 1;
        if (Root.Children.IndexOf(Info) == at) return;
        Root.Children.Remove(Info);
        Root.Children.Insert(at, Info);
    }

    /// <summary>For the mini player: leaves room for the buttons.</summary>
    public bool Compact
    {
        set
        {
            DecoderText.Visibility = OpenButton.Visibility = value ? Visibility.Collapsed : Visibility.Visible;
            VolumeSlider.Width = value ? 60 : 110;
            _compact = value;
            Reflow();
        }
    }

    private void OnScrubStart(object sender, DragStartedEventArgs e) => ((PlayerViewModel)DataContext).Scrubbing = true;

    private void OnScrubEnd(object sender, DragCompletedEventArgs e) => ((PlayerViewModel)DataContext).Scrubbing = false;

    private void OnOptions(object sender, RoutedEventArgs e) => ShowOptions((UIElement)sender, PlacementMode.Top);

    /// <summary>The playback menu, from its button or from a right click on the picture.</summary>
    public void ShowOptions(UIElement target, PlacementMode placement)
    {
        var player = (PlayerViewModel)DataContext;
        var window = Window.GetWindow(this)!;
        var menu = BuildOptions(player);
        var properties = new MenuItem { Header = L.T("Stream properties"), IsEnabled = player.CanShowProperties };
        properties.Click += (_, _) => MessageBox.Show(window, player.StreamProperties(), L.T("Stream properties"));
        menu.Items.Add(properties);
        // A menu takes its font from what it opens on, and the button's is the icon font: text came out as squares.
        menu.FontFamily = window.FontFamily;
        menu.PlacementTarget = target;
        menu.Placement = placement;
        menu.Closed += (_, _) => MenuOpen = false;
        MenuOpen = true;
        menu.IsOpen = true;
    }

    public static ContextMenu BuildOptions(PlayerViewModel player)
    {
        var menu = new ContextMenu();
        var tracks = player.Tracks;

        var last = new MenuItem { Header = L.T("Last channel"), InputGestureText = "L" };
        last.Click += (_, _) => player.PlayLastChannel?.Invoke();
        menu.Items.Add(last);

        var audio = Section(menu, L.T("Audio track"));
        foreach (var t in tracks.Where(t => t.Type == "audio"))
            Choice(audio, t.Label, t.Selected, () => player.SelectTrack("audio", t.Id));
        audio.IsEnabled = audio.Items.Count > 0;

        var subtitles = Section(menu, L.T("Subtitles"));
        Choice(subtitles, L.T("Off"), !tracks.Any(t => t.Type == "sub" && t.Selected), () => player.SelectTrack("sub", null));
        foreach (var t in tracks.Where(t => t.Type == "sub"))
            Choice(subtitles, t.Label, t.Selected, () => player.SelectTrack("sub", t.Id));
        subtitles.Items.Add(new Separator());
        Choice(subtitles, L.T("Load from file…"), false, player.LoadSubtitle);

        var picture = Section(menu, L.T("Picture"));
        foreach (var (label, aspect) in new[]
                 {
                     (L.T("Original shape"), Aspect.Auto), ("16:9", Aspect.Wide16By9), ("4:3", Aspect.Standard4By3),
                     ("21:9", Aspect.Cinema21By9), (L.T("Stretch to window"), Aspect.Stretch), (L.T("Zoom to fill"), Aspect.Fill),
                 })
            Choice(picture, label, player.Aspect == aspect, () => player.Aspect = aspect);

        if (player.CanSeek)
        {
            var again = new MenuItem { Header = L.T("Start from the beginning") };
            again.Click += (_, _) => player.StartOver();
            menu.Items.Add(again);
        }

        var speed = Section(menu, L.T("Speed"));
        speed.IsEnabled = player.CanChangeSpeed;
        foreach (var value in new[] { 0.5, 0.75, 1, 1.25, 1.5, 2 })
            Choice(speed, $"{value}×", player.Speed == value, () => player.Speed = value);

        var buffer = Section(menu, L.T("Network buffer"));
        foreach (var seconds in new[] { 0, 2, 5, 10 })
            Choice(buffer, seconds == 0 ? L.T("Automatic") : L.F("{0} seconds", seconds), player.BufferSeconds == seconds, () => player.BufferSeconds = seconds);

        var sleep = Section(menu, L.T("Sleep timer"));
        if (player.SleepMinutesLeft > 0) sleep.Items.Add(new MenuItem { Header = L.F("{0} minutes left", player.SleepMinutesLeft), IsEnabled = false });
        foreach (var minutes in new[] { 0, 30, 60, 90 })
            Choice(sleep, minutes == 0 ? L.T("Off") : L.F("{0} minutes", minutes), player.SleepMinutes == minutes, () => player.SleepMinutes = minutes);

        var stats = new MenuItem { Header = L.T("Playback statistics"), IsCheckable = true, IsChecked = player.ShowStats };
        stats.Click += (_, _) => player.ShowStats = stats.IsChecked;
        menu.Items.Add(stats);

        return menu;
    }

    private static MenuItem Section(ContextMenu menu, string header)
    {
        var item = new MenuItem { Header = header };
        menu.Items.Add(item);
        return item;
    }

    private static void Choice(MenuItem parent, string label, bool chosen, Action action)
    {
        // A TextBlock header: track names come from the stream and "_" must not become an access key.
        var item = new MenuItem { Header = new TextBlock { Text = label }, IsChecked = chosen };
        item.Click += (_, _) => action();
        parent.Items.Add(item);
    }
}
