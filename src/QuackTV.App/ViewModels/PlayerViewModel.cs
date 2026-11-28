using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using QuackTV.Core.Playback;
using QuackTV.Core.Playlists;

namespace QuackTV.App.ViewModels;

/// <summary>State and commands shared by the windowed control bar and the fullscreen overlay.</summary>
public sealed class PlayerViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly Func<nint> _videoWindow;
    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;
    private MpvPlayer? _player;
    private bool _paused, _muted, _active;
    private (string Url, ChannelEntry? Channel)? _last;
    private string _title = "";
    private double _volume = 100;
    private string _status = "Open a file or enter a stream address.", _decoder = "", _address = "";

    public PlayerViewModel(Func<nint> videoWindow, Action toggleFullscreen)
    {
        _videoWindow = videoWindow;
        PlayPause = new RelayCommand(() =>
        {
            if (Active) _player?.Command("cycle", "pause");
            else if (_last is { } last) Play(last.Url, last.Channel); // after stop or end of stream, play it again
        });
        Stop = new RelayCommand(() =>
        {
            _player?.Command("stop");
            Status = "Stopped";
            Active = false;
            Decoder = "";
        });
        Mute = new RelayCommand(() => _player?.Command("cycle", "mute"));
        Open = new RelayCommand(OpenFile);
        PlayAddress = new RelayCommand(() => OpenAddress(Address.Trim()));
        Fullscreen = new RelayCommand(toggleFullscreen);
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

    public bool Paused { get => _paused; private set { if (Change(ref _paused, value)) Notify(nameof(ShowPause)); } }
    private bool Active { get => _active; set { if (Change(ref _active, value)) Notify(nameof(ShowPause)); } }
    /// <summary>The play/pause button shows "pause" only while something is actually running.</summary>
    public bool ShowPause => Active && !Paused;
    public bool Muted { get => _muted; private set => Change(ref _muted, value); }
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
            _player?.Set("volume", _volume.ToString(CultureInfo.InvariantCulture));
        }
    }

    /// <summary>Something the user typed, dropped or chose: a stream, a media file or a playlist file.</summary>
    public void OpenAddress(string address)
    {
        if (AddPlaylistFile is not null && PlaylistService.IsPlaylistFile(address)) AddPlaylistFile(address);
        else Play(address);
    }

    public void Play(ChannelEntry channel) => Play(channel.Url, channel);

    private void Play(string url, ChannelEntry? channel = null)
    {
        if (!UrlPolicy.IsAllowed(url))
        {
            Status = "That address is not a supported stream or file.";
            return;
        }
        try
        {
            var player = _player ?? CreatePlayer();
            Status = "Opening…";
            player.Set("pause", "no");
            player.Load(url, channel?.UserAgent, channel?.Referrer, channel?.Headers);
            _last = (url, channel);
            Title = channel?.Name ?? "";
            Active = true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or InvalidOperationException)
        {
            Status = $"Playback engine unavailable: {ex.Message}";
        }
    }

    private void OpenFile()
    {
        var dialog = new OpenFileDialog { Title = "Open media file" };
        if (dialog.ShowDialog() == true) OpenAddress(dialog.FileName);
    }

    // Created on first playback so an idle app holds no decoder or GPU device.
    private MpvPlayer CreatePlayer()
    {
        var player = new MpvPlayer(_videoWindow());
        player.PropertyChanged += (name, value) => _ui.BeginInvoke(() => OnPlayerProperty(name, value));
        player.FileLoaded += () => _ui.BeginInvoke(() => Status = "Playing");
        player.Ended += error => _ui.BeginInvoke(() =>
        {
            Active = false;
            Status = error is null ? "Stream ended" : $"Can't play this stream: {error}";
            Decoder = "";
        });
        player.Set("volume", _volume.ToString(CultureInfo.InvariantCulture));
        return _player = player;
    }

    private void OnPlayerProperty(string name, string? value)
    {
        switch (name)
        {
            case "pause":
                Paused = value == "yes";
                if (Paused && Status == "Playing") Status = "Paused";
                else if (!Paused && Status == "Paused") Status = "Playing";
                break;
            case "mute": Muted = value == "yes"; break;
            case "volume" when double.TryParse(value, CultureInfo.InvariantCulture, out var v):
                Change(ref _volume, v, nameof(Volume));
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
        }
    }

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
        _player?.Dispose();
        _player = null;
    }
}
