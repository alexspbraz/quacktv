using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using QuackTV.Core.Logging;
using QuackTV.Core.Playback;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;

namespace QuackTV.App.ViewModels;

public enum Aspect { Auto, Wide16By9, Standard4By3, Cinema21By9, Stretch, Fill }

/// <summary>State and commands shared by the windowed control bar and the fullscreen overlay.</summary>
public sealed class PlayerViewModel : INotifyPropertyChanged, IDisposable
{
    // A live stream that shows nothing for this long is treated as dropped.
    private static readonly TimeSpan StallLimit = TimeSpan.FromSeconds(15);

    private readonly Func<nint> _videoWindow;
    private readonly AppSettings _settings;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private readonly ReconnectPolicy _reconnect = new();
    private readonly DispatcherTimer _retry = new();
    private readonly DispatcherTimer _stall = new() { Interval = StallLimit };
    private MpvPlayer? _player;
    private bool _paused, _muted, _active;
    private double _volume, _speed = 1;
    private string _status = "Open a file or enter a stream address.", _decoder = "", _address = "", _title = "";
    private (string Url, ChannelEntry? Channel)? _last;
    private string? _trackJson;
    private Aspect _aspect;
    private Dictionary<string, string> _engineOptions = [];

    public PlayerViewModel(Func<nint> videoWindow, AppSettings settings, Action toggleFullscreen, Action toggleMiniPlayer)
    {
        (_videoWindow, _settings) = (videoWindow, settings);
        (_volume, _muted) = (Math.Clamp(settings.Volume, 0, 100), settings.Muted);
        PlayPause = new RelayCommand(() =>
        {
            if (Active) _player?.Command("cycle", "pause");
            else if (_last is { } last) Play(last.Url, last.Channel); // after stop or end of stream, play it again
        });
        Stop = new RelayCommand(StopPlayback);
        Mute = new RelayCommand(() =>
        {
            Muted = !Muted;
            _player?.Set("mute", Muted ? "yes" : "no");
        });
        Open = new RelayCommand(OpenFile);
        PlayAddress = new RelayCommand(() => OpenAddress(Address.Trim()));
        Fullscreen = new RelayCommand(toggleFullscreen);
        MiniPlayer = new RelayCommand(toggleMiniPlayer);
        _retry.Tick += (_, _) =>
        {
            _retry.Stop();
            if (_last is { } last) Load(last.Url, last.Channel);
        };
        _stall.Tick += (_, _) =>
        {
            _stall.Stop();
            Dropped("the stream stopped responding", failed: true);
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
        }
    }

    public IReadOnlyList<MediaTrack> Tracks => MediaTrack.Parse(_trackJson);

    /// <param name="type">"audio" or "sub".</param>
    /// <param name="id">A track number, or null to turn the type off.</param>
    public void SelectTrack(string type, int? id) =>
        _player?.Set(type == "audio" ? "aid" : "sid", id?.ToString(CultureInfo.InvariantCulture) ?? "no");

    public void LoadSubtitle()
    {
        if (!Active) return;
        var dialog = new OpenFileDialog { Title = "Load subtitles", Filter = "Subtitles|*.srt;*.ass;*.ssa;*.vtt;*.sub|All files|*.*" };
        if (dialog.ShowDialog() == true) _player?.Command("sub-add", dialog.FileName, "select");
    }

    public Aspect Aspect
    {
        get => _aspect;
        set
        {
            if (Change(ref _aspect, value)) ApplyAspect();
        }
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

    public void Play(ChannelEntry channel)
    {
        if (!channel.IsProtected)
        {
            Play(channel.Url, channel);
            return;
        }
        // Loading it would show a black picture that claims to be playing.
        StopPlayback();
        _last = null;
        Title = channel.Name;
        Status = "is DRM-protected: can't play.";
    }

    /// <summary>Shows a short message, such as the channel number being typed.</summary>
    public void Announce(string message) => Status = message;

    private void Play(string url, ChannelEntry? channel = null)
    {
        if (!UrlPolicy.IsAllowed(url))
        {
            Status = "That address is not a supported stream or file.";
            return;
        }
        _reconnect.Reset();
        _last = (url, channel);
        Log.Info($"play {channel?.Name} {url}");
        Speed = 1;
        _player?.Set("speed", "1"); // a live channel cannot take over the speed of the film before it
        Title = channel?.Name ?? "";
        Load(url, channel);
    }

    private void Load(string url, ChannelEntry? channel)
    {
        _retry.Stop();
        _stall.Stop();
        try
        {
            var player = _player ?? CreatePlayer();
            Status = "Opening…";
            _last = (url, channel);
            Active = true;
            player.Set("pause", "no");
            player.Load(url, channel?.UserAgent, channel?.Referrer, channel?.Headers);
            if (ReconnectPolicy.Applies(url, failed: true)) _stall.Start(); // a server that never answers
        }
        catch (Exception ex) when (ex is DllNotFoundException or InvalidOperationException)
        {
            Active = false;
            Status = $"Playback engine unavailable: {ex.Message}";
            Log.Error($"engine: {ex}");
        }
    }

    private void StopPlayback()
    {
        _retry.Stop();
        _stall.Stop();
        _player?.Command("stop");
        Status = "Stopped";
        Active = false;
        Decoder = "";
    }

    // The stream ended or broke: try again, or say why not.
    private void Dropped(string? error, bool failed)
    {
        _stall.Stop();
        if (!Active) return;
        Log.Warn($"stream dropped: {error ?? "ended"}");
        if (_last is { } last && ReconnectPolicy.Applies(last.Url, failed, last.Channel?.Kind == ChannelKind.Vod) && _reconnect.Next(DateTimeOffset.UtcNow) is { } delay)
        {
            _player?.Command("stop");
            Status = $"Reconnecting in {delay.TotalSeconds:0} s (attempt {_reconnect.Attempt} of {ReconnectPolicy.MaxAttempts})";
            _retry.Interval = delay;
            _retry.Start();
            return;
        }
        _player?.Command("stop");
        Active = false;
        Status = error is null ? "Stream ended" : $"Can't play this stream: {error}";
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

    private void OpenFile()
    {
        var dialog = new OpenFileDialog { Title = "Open media or playlist file" };
        if (dialog.ShowDialog() == true) OpenAddress(dialog.FileName);
    }

    // Created on first playback so an idle app holds no decoder or GPU device.
    private MpvPlayer CreatePlayer()
    {
        _engineOptions = _settings.EngineOptions();
        var player = new MpvPlayer(_videoWindow(), _engineOptions);
        player.Message += (level, text) => Log.Target?.Write(level, text); // redacted by the log
        // Events queued by an engine that has since been replaced (a settings change) are ignored.
        void OnUi(Action action) => _ui.BeginInvoke(() =>
        {
            if (player == _player) action();
        });
        player.PropertyChanged += (name, value) => OnUi(() => OnPlayerProperty(name, value));
        player.FileLoaded += () => OnUi(() =>
        {
            Status = "Playing";
            _reconnect.Playing(DateTimeOffset.UtcNow);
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
                if (Paused && Status == "Playing") Status = "Paused";
                else if (!Paused && Status == "Paused") Status = "Playing";
                break;
            // Idle although it should be playing: buffering, or a stream that has silently stopped.
            case "core-idle":
                _stall.Stop();
                if (value == "yes" && Active && !Paused && !_retry.IsEnabled && _last is { } last && ReconnectPolicy.Applies(last.Url, true))
                    _stall.Start();
                break;
            case "paused-for-cache":
                if (value == "yes") Status = "Buffering…";
                else if (Status.StartsWith("Buffering")) Status = "Playing";
                break;
            case "cache-buffering-state" when Status.StartsWith("Buffering") && value is not null:
                Status = $"Buffering… {value}%";
                break;
            case "hwdec-current":
                Decoder = value switch { null or "" => "", "no" => "Software decoding", _ => $"Hardware: {value}" };
                break;
            case "track-list":
                _trackJson = value;
                break;
        }
    }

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
        _retry.Stop();
        _stall.Stop();
        _player?.Dispose();
        _player = null;
    }
}
