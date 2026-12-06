using QuackTV.Core.Localization;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using QuackTV.Core.Logging;
using QuackTV.Core.Playback;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;

namespace QuackTV.Core.ViewModels;

public enum Aspect { Auto, Wide16By9, Standard4By3, Cinema21By9, Stretch, Fill }

/// <summary>State and commands shared by the windowed control bar and the fullscreen overlay.</summary>
public sealed class PlayerViewModel : INotifyPropertyChanged, IDisposable
{
    // A live stream that shows nothing for this long is treated as dropped.
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(15);

    private readonly Func<nint> _videoWindow;
    private readonly AppSettings _settings;
    private readonly Action<Action> _post = UiPlatform.Current.Poster();
    private readonly ReconnectPolicy _reconnect = new();
    private readonly IUiTimer _retry = UiPlatform.Current.Timer(TimeSpan.Zero);
    private readonly IUiTimer _stall = UiPlatform.Current.Timer(StallLimit);
    private readonly FreezeWatch _freeze = new();
    private readonly IUiTimer _watch = UiPlatform.Current.Timer(TimeSpan.FromSeconds(1));
    private MpvPlayer? _player;
    private bool _paused, _muted, _active;
    private double _volume, _speed = 1;
    private string _status = L.T("Open a file or enter a stream address."), _decoder = "", _address = "", _title = "";
    private (string Url, ChannelEntry? Channel)? _last;
    private string? _trackJson;
    private Aspect _aspect;
    private Dictionary<string, string> _engineOptions = [];
    private readonly IUiTimer _progress = UiPlatform.Current.Timer(TimeSpan.FromMilliseconds(500));
    private double _position, _duration;
    private readonly IUiTimer _sleep = UiPlatform.Current.Timer(TimeSpan.Zero);
    private DateTimeOffset _sleepAt;
    private int _sleepMinutes;
    private readonly IUiTimer _info = UiPlatform.Current.Timer(TimeSpan.FromSeconds(1));
    private bool _loaded, _scrubbing;
    private int _ticks;
    private double _resumed, _brokeAt;

    public PlayerViewModel(Func<nint> videoWindow, AppSettings settings, Action toggleFullscreen, Action toggleMiniPlayer)
    {
        (_videoWindow, _settings) = (videoWindow, settings);
        (_volume, _muted) = (Math.Clamp(settings.Volume, 0, 100), settings.Muted);
        PlayPause = new RelayCommand(() =>
        {
            if (_protectedActive) _protected!.SetPaused(!Paused);
            else if (Active) _player?.Command("cycle", "pause");
            // after stop or end of stream, play it again, with the player it belongs to
            else if (_last is { Channel: { } channel } && UsesProtected(channel)) Play(channel);
            else if (_last is { } last) Play(last.Url, last.Channel);
        });
        Stop = new RelayCommand(StopPlayback);
        Mute = new RelayCommand(() =>
        {
            Muted = !Muted;
            _player?.Set("mute", Muted ? "yes" : "no");
            if (_protectedActive) _protected!.SetVolume(Volume, Muted);
        });
        Open = new RelayCommand(OpenFile);
        PlayAddress = new RelayCommand(() => OpenAddress(Address.Trim()));
        Fullscreen = new RelayCommand(toggleFullscreen);
        MiniPlayer = new RelayCommand(toggleMiniPlayer);
        _retry.Tick += () =>
        {
            _retry.Stop();
            if (_last is { } last) Load(last.Url, last.Channel, _brokeAt);
        };
        _progress.Tick += () => ReadProgress();
        _watch.Tick += LookForFreeze;
        _info.Tick += () => DrawInfo();
        _sleep.Tick += FallAsleep;
        _stall.Tick += () =>
        {
            _stall.Stop();
            Dropped(L.T("the stream stopped responding"), failed: true);
        };
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Set by the window: a channel list is added to the library instead of being played.</summary>
    public Action<string>? AddPlaylistFile { get; set; }

    public ICommand PlayPause { get; }
    public ICommand Stop { get; }
    public ICommand Mute { get; }
    public ICommand Open { get; }
    public ICommand PlayAddress { get; }
    public ICommand Fullscreen { get; }
    public ICommand MiniPlayer { get; }

    public bool Paused { get => _paused; private set { if (Change(ref _paused, value)) Notify(nameof(ShowPause)); } }
    private bool Active { get => _active; set { if (Change(ref _active, value)) Notify(nameof(ShowPause)); } }
    /// <summary>The play/pause button shows "pause" only while something is actually running.</summary>
    public bool ShowPause => Active && !Paused;
    public bool Muted { get => _muted; private set { if (Change(ref _muted, value)) _settings.Muted = value; } }
    public string Status { get => _status; private set => Change(ref _status, value); }
    public string Decoder { get => _decoder; private set => Change(ref _decoder, value); }
    public string Address { get => _address; set => Change(ref _address, value); }
    /// <summary>Name of the channel being played.</summary>
    public string Title { get => _title; private set => Change(ref _title, value); }

    public double Volume
    {
        get => _volume;
        set
        {
            if (!Change(ref _volume, Math.Clamp(value, 0, 100))) return;
            _settings.Volume = _volume;
            _player?.Set("volume", Text(_volume));
            if (_protectedActive) _protected!.SetVolume(_volume, Muted);
        }
    }

    public IReadOnlyList<MediaTrack> Tracks => MediaTrack.Parse(_trackJson);

    /// <param name="type">"audio" or "sub".</param>
    /// <param name="id">A track number, or null to turn the type off.</param>
    public void SelectTrack(string type, int? id) =>
        _player?.Set(type == "audio" ? "aid" : "sid", id?.ToString(CultureInfo.InvariantCulture) ?? "no");

    public async void LoadSubtitle()
    {
        if (!Active) return;
        var file = await UiPlatform.Current.PickFileAsync(L.T("Load subtitles"),
            new FileKind(L.T("Subtitles"), "*.srt", "*.ass", "*.ssa", "*.vtt", "*.sub"), new FileKind(L.T("All files"), "*.*"));
        if (file is not null) _player?.Command("sub-add", file, "select");
    }

    public Aspect Aspect
    {
        get => _aspect;
        set
        {
            if (Change(ref _aspect, value)) ApplyAspect();
        }
    }

    /// <summary>Set by the window: where a recording was left, and how to remember it.</summary>
    public Func<string, double>? ResumeAt { get; set; }
    public Action<string, double, double>? SaveResume { get; set; }

    /// <summary>Extra engine options, for tests that run without a window.</summary>
    public IReadOnlyDictionary<string, string>? EngineOverrides { get; set; }

    /// <summary>A film, episode or file that is loaded and has a length: it gets the seek bar.</summary>
    public bool CanSeek => Active && _loaded && _duration > 0 && (_protectedActive || CanChangeSpeed); // the protected player gives live streams no length

    public double Duration => _duration;

    /// <summary>Seconds into the recording. Setting it seeks, unless the slider is still being dragged.</summary>
    public double Position
    {
        get => _position;
        set
        {
            if (!CanSeek) return;
            ShowPosition(Math.Clamp(value, 0, _duration));
            if (!_scrubbing) SeekTo(_position);
        }
    }

    public string TimeText => CanSeek ? $"{Clock(_position)} / {Clock(_duration)}" : "";

    /// <summary>True while the slider's thumb is held; the jump happens on release.</summary>
    public bool Scrubbing
    {
        get => _scrubbing;
        set
        {
            if (_scrubbing == value) return;
            _scrubbing = value;
            if (!value && CanSeek) SeekTo(_position);
        }
    }

    public void Skip(double seconds)
    {
        if (CanSeek) Position = _position + seconds;
    }

    public void StartOver()
    {
        if (!CanSeek) return;
        _resumed = 0;
        Position = 0;
        Status = Paused ? L.T("Paused") : L.T("Playing");
    }

    private void SeekTo(double seconds)
    {
        if (_protectedActive) _protected!.Seek(seconds);
        else _player?.Command("seek", Text(seconds), "absolute");
    }

    private void ShowPosition(double seconds)
    {
        _position = seconds;
        Notify(nameof(Position));
        Notify(nameof(TimeText));
    }

    private void ReadProgress()
    {
        if (_player is null || !_loaded || _protectedActive) return;
        if (Number(_player.Get("duration")) is { } duration && duration != _duration)
        {
            _duration = duration;
            Notify(nameof(Duration));
            Notify(nameof(CanSeek));
        }
        // Right after a seek the engine can still report the old time for a moment; the next tick corrects it.
        if (!_scrubbing && Number(_player.Get("time-pos")) is { } position) ShowPosition(position);
        if (++_ticks % 20 == 0) RememberPosition(); // every 10 s, in case the PC goes down
    }

    private void RememberPosition()
    {
        if (CanSeek && _last is { } last) SaveResume?.Invoke(last.Channel?.ResumeAs ?? last.Url, _position, _duration);
    }

    private void ForgetProgress()
    {
        _progress.Stop();
        (_loaded, _scrubbing, _position, _duration, _ticks) = (false, false, 0, 0, 0);
        Notify(nameof(CanSeek));
        Notify(nameof(Position));
        Notify(nameof(Duration));
        Notify(nameof(TimeText));
    }

    private static double? Number(string? text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : null;

    private static string Clock(double seconds)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return time.ToString(time.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>Only for recordings: a live stream played faster runs out of data, and slower falls out of its window.</summary>
    public bool CanChangeSpeed => _last is not { } last || !ReconnectPolicy.Applies(last.Url, failed: false, last.Channel?.Kind == ChannelKind.Vod);

    /// <summary>Playback speed; goes back to normal for the next channel.</summary>
    public double Speed
    {
        get => _speed;
        set
        {
            if (Change(ref _speed, CanChangeSpeed ? Math.Clamp(value, 0.25, 4) : 1)) _player?.Set("speed", Text(_speed));
        }
    }

    public int BufferSeconds
    {
        get => _settings.BufferSeconds;
        set
        {
            _settings.BufferSeconds = value;
            Notify(nameof(BufferSeconds));
            ApplyBuffer(); // used from the next load
        }
    }

    /// <summary>Something the user typed or chose: a stream, a media file or a playlist file.</summary>
    public void OpenAddress(string address)
    {
        if (AddPlaylistFile is not null && PlaylistService.IsPlaylistFile(address)) AddPlaylistFile(address);
        else Play(address);
    }

    private IProtectedPlayer? _protected;
    private bool _protectedActive, _showProtected;

    /// <summary>Set by the window on platforms that can play licensed streams.</summary>
    public IProtectedPlayer? Protected
    {
        get => _protected;
        set
        {
            _protected = value;
            if (value is not null) value.State += state => _post(() => OnProtected(state));
        }
    }

    /// <summary>True while the protected player has the picture instead of the usual one.</summary>
    public bool ShowProtected { get => _showProtected; private set => Change(ref _showProtected, value); }

    private bool UsesProtected(ChannelEntry channel) => _protected is not null && channel.Drm is not null && DrmSettings.Handles(channel);

    private void PlayProtected(ChannelEntry channel)
    {
        StopPlayback();
        _last = (channel.Url, channel);
        _reconnect.Reset();
        Title = channel.Name;
        Log.Info($"play protected {channel.Name} {channel.Url}");
        _protectedActive = true;
        ShowProtected = true;
        Active = true;
        Paused = false;
        Status = L.T("Opening…");
        Decoder = L.F("Protected ({0})", channel.Drm!.SystemName);
        _protected!.Play(channel.Drm, channel.Url, Volume, Muted);
    }

    private void EndProtected()
    {
        if (!_protectedActive) return;
        _protectedActive = false;
        ShowProtected = false;
        _protected!.Stop();
    }

    private void OnProtected(ProtectedState state)
    {
        if (!_protectedActive) return; // a late word from a stream already left
        switch (state.Kind)
        {
            case "playing" or "paused":
                Paused = state.Kind == "paused";
                Status = Paused ? L.T("Paused") : L.T("Playing");
                _loaded = true;
                if (state.Duration != _duration)
                {
                    _duration = state.Duration;
                    Notify(nameof(Duration));
                }
                Notify(nameof(CanSeek));
                if (!_scrubbing) ShowPosition(state.Position);
                break;
            case "buffering":
                Status = L.T("Buffering…");
                break;
            case "ended":
                EndProtected();
                Active = false;
                Decoder = "";
                Status = L.T("Stream ended");
                break;
            case "error":
                EndProtected();
                Active = false;
                Decoder = "";
                Log.Warn($"protected playback failed: {state.Code}");
                Status = state.Code switch
                {
                    "license" => L.T("The license server refused or could not be reached."),
                    "unsupported" => L.T("This computer cannot play this kind of protection."),
                    "network" => L.T("Cannot reach the stream, or its server does not allow this player."),
                    "runtime" => L.T("Install the Microsoft Edge WebView2 Runtime to play protected channels."),
                    "insecure" => L.T("Protected streams need an https address."),
                    _ => L.T("Protected playback failed."),
                };
                break;
        }
    }

    public void Play(ChannelEntry channel)
    {
        if (UsesProtected(channel))
        {
            PlayProtected(channel);
            return;
        }
        if (!channel.IsProtected)
        {
            Play(channel.Url, channel);
            return;
        }
        // Loading it would show a black picture that claims to be playing.
        StopPlayback();
        _last = null;
        Title = channel.Name;
        Status = L.T("can't play (DRM-protected)");
        NoticeTitle = L.F("{0} is protected (DRM)", channel.Name);
    }

    private string _noticeTitle = "";

    /// <summary>Why there is no picture, shown in place of the video. Empty when there is nothing to explain.</summary>
    public string NoticeTitle
    {
        get => _noticeTitle;
        private set
        {
            if (Change(ref _noticeTitle, value)) Notify(nameof(HasNotice));
        }
    }

    public bool HasNotice => _noticeTitle.Length > 0;

    /// <summary>Shows a short message, such as the channel number being typed.</summary>
    public void Announce(string message) => Status = message;

    private void Play(string url, ChannelEntry? channel = null)
    {
        if (!UrlPolicy.IsAllowed(url))
        {
            Status = L.T("That address is not a supported stream or file.");
            return;
        }
        RememberPosition();
        _reconnect.Reset();
        _last = (url, channel);
        Log.Info($"play {channel?.Name} {url}");
        Speed = 1;
        _player?.Set("speed", "1"); // a live channel cannot take over the speed of the film before it
        Title = channel?.Name ?? "";
        var recording = !ReconnectPolicy.Applies(url, failed: false, channel?.Kind == ChannelKind.Vod);
        _resumed = recording ? ResumeAt?.Invoke(channel?.ResumeAs ?? url) ?? 0 : 0;
        Load(url, channel, _resumed);
    }

    private void Load(string url, ChannelEntry? channel, double startAt = 0)
    {
        EndProtected();
        ForgetProgress();
        NoticeTitle = "";
        _badCertificate = false;
        StopWatching();
        _retry.Stop();
        _stall.Stop();
        try
        {
            var player = _player ?? CreatePlayer();
            Status = L.T("Opening…");
            _last = (url, channel);
            Active = true;
            player.Set("pause", "no");
            player.Load(url, channel?.UserAgent, channel?.Referrer, channel?.Headers, startAt);
            if (ReconnectPolicy.Applies(url, failed: true)) _stall.Start(); // a server that never answers
        }
        catch (Exception ex) when (ex is DllNotFoundException or InvalidOperationException)
        {
            Active = false;
            Status = L.F("Playback engine unavailable: {0}", ex.Message);
            Log.Error($"engine: {ex}");
        }
    }

    private void StopPlayback()
    {
        EndProtected();
        RememberPosition();
        ForgetProgress();
        NoticeTitle = "";
        StopWatching();
        _retry.Stop();
        _stall.Stop();
        _player?.Command("stop");
        Status = L.T("Stopped");
        Active = false;
        Decoder = "";
    }

    private bool _badCertificate;

    private void RefuseCertificate()
    {
        _retry.Stop();
        _stall.Stop();
        _player?.Command("stop");
        Active = false;
        Decoder = "";
        Status = L.T("The server's security certificate was refused. Checking can be turned off in Settings.");
    }

    /// <summary>Set by the window: true while the picture cannot be seen, as when minimized.</summary>
    public Func<bool>? PictureHidden { get; set; }

    private void StopWatching()
    {
        _watch.Stop();
        _freeze.Reset();
    }

    // A decoder can stop delivering pictures while the sound goes on; loading the channel again cures it.
    private void LookForFreeze()
    {
        if (_player is null || !_loaded || !Active || Paused || _retry.IsEnabled || _protectedActive || !_settings.AutoReconnect
            || PictureHidden?.Invoke() == true || _player.Get("paused-for-cache") == "yes" || _player.Get("current-tracks/video/image") != "no")
        {
            _freeze.Reset();
            return;
        }
        // Both change with every picture the renderer draws. A renderer that has neither is never judged.
        var delay = _player.Get("vo-presentation-delay");
        var picture = delay is null ? null : delay + _player.Get("vo-passes");
        if (!_freeze.Frozen(Environment.TickCount64, picture, Number(_player.Get("audio-pts")))) return;
        Dropped(L.T("the picture froze"), failed: true);
    }

    // The stream ended or broke: try again, or say why not.
    private void Dropped(string? error, bool failed)
    {
        _stall.Stop();
        StopWatching();
        if (!Active) return;
        // The computer has no way to play sound: the stream is fine, so reconnecting would only hide the reason.
        if (error == "audio output initialization failed")
        {
            _player?.Command("stop");
            Active = false;
            Decoder = "";
            Status = L.T("No audio device found. Connect speakers or headphones.");
            return;
        }
        // Trying again cannot mend a certificate, and "can't reach" would hide the way out.
        if (_badCertificate && !_reconnect.Played)
        {
            RefuseCertificate();
            return;
        }
        Log.Warn($"stream dropped: {error ?? "ended"}");
        // A broken-off film continues where it broke; a finished one is forgotten.
        _brokeAt = CanSeek && failed ? _position : 0;
        if (CanSeek && _last is { } done) SaveResume?.Invoke(done.Channel?.ResumeAs ?? done.Url, failed ? _position : _duration, _duration);
        ForgetProgress();
        if (_settings.AutoReconnect && _last is { } last && ReconnectPolicy.Applies(last.Url, failed, last.Channel?.Kind == ChannelKind.Vod) && _reconnect.Next(DateTimeOffset.UtcNow) is { } delay)
        {
            _player?.Command("stop");
            Status = L.F("Reconnecting in {0} s (attempt {1} of {2})", (int)delay.TotalSeconds, _reconnect.Attempt, _reconnect.Limit);
            _retry.Interval = delay;
            _retry.Start();
            return;
        }
        _player?.Command("stop");
        Active = false;
        var unreachable = !_reconnect.Played && _last is { } never && ReconnectPolicy.Applies(never.Url, true)
            && (error == "loading failed" || error == L.T("the stream stopped responding"));
        Status = unreachable ? L.T("Can't reach this stream.")
            : error is null ? L.T("Stream ended") : L.F("Can't play this stream: {0}", error);
        Decoder = "";
    }

    /// <summary>After the settings window: restarts the engine if its options changed, resuming what was on.</summary>
    public void ApplySettings()
    {
        ApplyBuffer();
        if (_player is null) return;
        var wanted = _settings.EngineOptions();
        if (wanted.Count == _engineOptions.Count && !wanted.Except(_engineOptions).Any()) return;

        var resume = Active ? _last : null;
        StopPlayback();
        _player.Dispose();
        _player = null;
        if (resume is { } last) Play(last.Url, last.Channel);
    }

    /// <summary>Facts for a problem report; no addresses.</summary>
    public string Diagnostics() => _player is null
        ? "player: not started"
        : $"player: {_player.Get("mpv-version")}, hwdec {_player.Get("hwdec-current") ?? "-"}, video {_player.Get("video-codec") ?? "-"}, "
          + $"audio {_player.Get("audio-codec") ?? "-"}, dropped frames {_player.Get("frame-drop-count") ?? "-"}";

    /// <summary>Set by the window: back to the channel watched before this one.</summary>
    public Action? PlayLastChannel { get; set; }

    /// <summary>Playback stops after this many minutes; 0 switches the timer off. Not kept between runs.</summary>
    public int SleepMinutes
    {
        get => _sleepMinutes;
        set
        {
            _sleep.Stop();
            _sleepMinutes = Math.Max(0, value);
            if (_sleepMinutes > 0)
            {
                _sleep.Interval = TimeSpan.FromMinutes(_sleepMinutes);
                _sleepAt = DateTimeOffset.UtcNow + _sleep.Interval;
                _sleep.Start();
            }
            Notify(nameof(SleepMinutes));
        }
    }

    /// <summary>Whole minutes until the sleep timer stops playback, or 0 when it is off.</summary>
    public int SleepMinutesLeft => _sleepMinutes == 0 ? 0 : Math.Max(1, (int)Math.Ceiling((_sleepAt - DateTimeOffset.UtcNow).TotalMinutes));

    /// <summary>What the sleep timer does when its time is up.</summary>
    public void FallAsleep()
    {
        SleepMinutes = 0;
        StopPlayback();
        Status = L.T("Stopped by the sleep timer.");
    }

    private bool _showInfo;

    /// <summary>What is playing and how it is going, drawn by the engine over the picture.</summary>
    public bool ShowInfo
    {
        get => _showInfo;
        set
        {
            if (!Change(ref _showInfo, value)) return;
            if (value) _info.Start();
            else
            {
                _info.Stop();
                _player?.Command("show-text", "");
            }
            DrawInfo();
        }
    }

    private void DrawInfo()
    {
        if (!_showInfo || !Active || !_loaded || _protectedActive || _player is null) return;
        _player.Set("osd-font", OperatingSystem.IsWindows() ? "Consolas" : "monospace"); // fixed width, for the columns
        _player.Set("osd-font-size", "28");
        // show-text expands "$"; the time is a little over the timer's, so the text does not blink.
        _player.Command("show-text", StreamInfo.Columns(StreamInfo.Rows(_player.Get)).Replace("$", "$$"), "1500");
    }

    private async void OpenFile()
    {
        if (await UiPlatform.Current.PickFileAsync(L.T("Open media or playlist file")) is { } file) OpenAddress(file);
    }

    // Created on first playback so an idle app holds no decoder or GPU device.
    private MpvPlayer CreatePlayer()
    {
        _engineOptions = _settings.EngineOptions();
        var options = new Dictionary<string, string>(_engineOptions);
        foreach (var (name, value) in EngineOverrides ?? new Dictionary<string, string>()) options[name] = value;
        var player = new MpvPlayer(_videoWindow(), options);
        player.Message += (level, text) => Log.Target?.Write(level, text); // redacted by the log
        player.Message += (_, text) =>
        {
            // With a picture, the engine carries on silently; say why there is no sound.
            if (text.Contains("audio device -> no sound", StringComparison.Ordinal))
                _post(() =>
                {
                    if (player == _player && !_protectedActive && Active) Status = L.T("No audio device: playing without sound.");
                });
        };
        // Events queued by an engine that has since been replaced (a settings change) are ignored.
        void OnUi(Action action) => _post(() =>
        {
            if (player == _player && !_protectedActive) action(); // it may still be winding down
        });
        player.Message += (_, text) =>
        {
            if (!MpvPlayer.IsCertificateError(text)) return;
            OnUi(() =>
            {
                _badCertificate = true;
                // The engine may report the end before the reason: by then a retry is waiting or it was given up.
                if (!_reconnect.Played && (_retry.IsEnabled || !Active)) RefuseCertificate();
            });
        };
        player.PropertyChanged += (name, value) => OnUi(() => OnPlayerProperty(name, value));
        player.FileLoaded += () => OnUi(() =>
        {
            Status = _resumed > 0 ? L.F("Resumed at {0}", Clock(_resumed)) : L.T("Playing");
            _reconnect.Playing(DateTimeOffset.UtcNow);
            _loaded = true;
            if (CanChangeSpeed) _progress.Start();
            else if (OperatingSystem.IsWindows()) _watch.Start(); // live channels; not tried on other systems
            ReadProgress();
        });
        player.Ended += error => OnUi(() => Dropped(error, failed: error is not null));
        _player = player;
        player.Set("volume", Text(_volume));
        player.Set("mute", Muted ? "yes" : "no");
        ApplyAspect();
        ApplyBuffer();
        return player;
    }

    private void ApplyAspect()
    {
        _player?.Set("video-aspect-override", _aspect switch
        {
            Aspect.Wide16By9 => "16:9",
            Aspect.Standard4By3 => "4:3",
            Aspect.Cinema21By9 => "21:9",
            _ => "no",
        });
        _player?.Set("keepaspect", _aspect == Aspect.Stretch ? "no" : "yes");
        _player?.Set("panscan", _aspect == Aspect.Fill ? "1" : "0");
    }

    private void ApplyBuffer()
    {
        var seconds = Math.Clamp(_settings.BufferSeconds, 0, 60);
        _player?.Set("cache-pause-initial", seconds > 0 ? "yes" : "no");
        _player?.Set("cache-pause-wait", Text(seconds > 0 ? seconds : 1));
        // A chosen buffer must fit: 10 s of a 4K stream is far more than the default cache.
        _player?.Set("demuxer-max-bytes", seconds > 2 ? "96MiB" : "32MiB");
    }

    private void OnPlayerProperty(string name, string? value)
    {
        switch (name)
        {
            case "pause":
                Paused = value == "yes";
                if (Paused) _stall.Stop();
                if (Paused && Status == L.T("Playing")) Status = L.T("Paused");
                else if (!Paused && Status == L.T("Paused")) Status = L.T("Playing");
                break;
            // Idle although it should be playing: buffering, or a stream that has silently stopped.
            case "core-idle":
                _stall.Stop();
                if (value == "yes" && Active && !Paused && !_retry.IsEnabled && _last is { } last && ReconnectPolicy.Applies(last.Url, true))
                    _stall.Start();
                break;
            case "paused-for-cache":
                if (value == "yes") Status = L.T("Buffering…");
                else if (IsBuffering) Status = L.T("Playing");
                break;
            case "cache-buffering-state" when IsBuffering && value is not null:
                Status = L.F("Buffering… {0}%", value);
                break;
            case "hwdec-current":
                Decoder = value switch { null or "" => "", "no" => L.T("Software decoding"), _ => L.F("Hardware: {0}", value) };
                break;
            case "track-list":
                _trackJson = value;
                break;
        }
    }

    // The status shows "Buffering…" with or without a percentage.
    private bool IsBuffering => Status.StartsWith(L.T("Buffering…"), StringComparison.Ordinal);

    private static string Text(double value) => value.ToString(CultureInfo.InvariantCulture);

    private bool Change<T>(ref T field, T value, [CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }

    private void Notify(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    public void Dispose()
    {
        RememberPosition();
        _progress.Stop();
        _info.Stop();
        _sleep.Stop();
        _watch.Stop();
        _retry.Stop();
        _stall.Stop();
        _player?.Dispose();
        _player = null;
    }
}
