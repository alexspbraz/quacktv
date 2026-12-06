using QuackTV.Core.Localization;
using System.Runtime.InteropServices;
using System.Text;
using static QuackTV.Core.Playback.MpvNative;

namespace QuackTV.Core.Playback;

/// <summary>One libmpv handle for the app's lifetime. Events are raised on the mpv event thread; never Dispose from a handler.</summary>
public sealed class MpvPlayer : IDisposable
{
    private static readonly string[] Observed =
        { "pause", "core-idle", "paused-for-cache", "cache-buffering-state", "hwdec-current", "track-list" };

    // Playlist content must never run anything: no user config, no scripts, no youtube-dl hook.
    private static readonly (string, string)[] Options =
    {
        ("config", "no"), ("load-scripts", "no"), ("ytdl", "no"), ("osc", "no"), ("terminal", "no"),
        ("input-default-bindings", "no"), ("input-vo-keyboard", "no"), ("input-cursor", "no"),
        ("idle", "yes"), ("vo", "gpu-next"), ("hwdec", "auto-safe"),
        ("cache", "yes"), ("network-timeout", "15"),
        ("tls-verify", "yes"), // most Linux builds default to no: anyone on the way could pose as the server
        // Live TV needs read-ahead but no rewind (no timeshift), so keep both buffers bounded.
        ("demuxer-max-bytes", "32MiB"), ("demuxer-max-back-bytes", "2MiB"),
        ("stream-lavf-o", "reconnect=1,reconnect_streamed=1,reconnect_delay_max=5"),
    };

    private readonly object _gate = new();
    private readonly Thread _events;
    private nint _ctx;
    private volatile bool _stopping;

    public event Action<string, string?>? PropertyChanged;
    public event Action? FileLoaded;
    /// <summary>Warnings and errors from mpv. The text can contain addresses: only write it through the redactor.</summary>
    public event Action<string, string>? Message;
    /// <summary>Playback finished: null on a normal end of stream, otherwise mpv's error text.</summary>
    public event Action<string?>? Ended;

    /// <param name="window">Native window (HWND or X11 id) to render into, or 0 for none.</param>
    public MpvPlayer(nint window, IReadOnlyDictionary<string, string>? overrides = null)
    {
        _ctx = mpv_create();
        if (_ctx == 0) throw new InvalidOperationException(L.T("libmpv could not be created."));

        foreach (var (name, value) in Options) mpv_set_option_string(_ctx, name, value);
        if (OperatingSystem.IsWindows())
        {
            mpv_set_option_string(_ctx, "gpu-api", "d3d11");
            mpv_set_option_string(_ctx, "vo", "gpu-next,gpu,direct3d"); // if the first cannot start, try the older ones
        }
        else if (window != 0)
        {
            // Embedding works through X11 only: left to choose, mpv takes Wayland, ignores wid and aborts the process.
            mpv_set_option_string(_ctx, "gpu-context", "x11egl");
            mpv_set_option_string(_ctx, "vo", "gpu-next,x11"); // x11 needs no graphics card; "gpu" would show black without one
            mpv_set_option_string(_ctx, "hwdec", "nvdec,vaapi,nvdec-copy,vaapi-copy"); // automatic also tries Vulkan decoding, which gave no frames
        }
        if (window != 0) mpv_set_option_string(_ctx, "wid", ((long)window).ToString());
        if (overrides != null)
            foreach (var (name, value) in overrides) mpv_set_option_string(_ctx, name, value);

        var error = mpv_initialize(_ctx);
        if (error < 0)
        {
            mpv_terminate_destroy(_ctx);
            throw new InvalidOperationException(L.F("libmpv failed to start: {0}", ErrorText(error)));
        }
        foreach (var name in Observed) mpv_observe_property(_ctx, 0, name, FormatString);
        mpv_request_log_messages(_ctx, "warn");

        _events = new Thread(EventLoop) { IsBackground = true, Name = "mpv events" };
        _events.Start();
    }

    /// <summary>Whether a line from <see cref="Message"/> says the server's certificate was refused. The wording is the TLS library's.</summary>
    public static bool IsCertificateError(string message) =>
        message.Contains("SSL peer certificate", StringComparison.OrdinalIgnoreCase) // curl: this line is out before playback is reported ended
        || message.Contains("certificate verification failed", StringComparison.OrdinalIgnoreCase)
        || message.Contains("certificate failed verification", StringComparison.OrdinalIgnoreCase);

    /// <summary>The caller validates the address with UrlPolicy first. Options apply to this file only.</summary>
    /// <param name="headers">"Name: value" lines; values contain no commas.</param>
    public void Load(string url, string? userAgent = null, string? referrer = null, string? headers = null, double startAt = 0)
    {
        var options = new List<string>();
        Add("user-agent", userAgent);
        Add("referrer", referrer);
        Add("http-header-fields", headers?.Replace('\n', ','));
        Add("start", startAt > 0 ? startAt.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : null);
        // mpv 0.38 (client API 2.3) added the "index" argument; older ones, as on Ubuntu 24.04, reject it.
        if ((MpvNative.mpv_client_api_version() & 0xFFFFFFFF) >= 0x20003)
            Command("loadfile", url, "replace", "-1", string.Join(',', options));
        else Command("loadfile", url, "replace", string.Join(',', options));

        // %n%value is mpv's length-prefixed quoting (in bytes): the value cannot break out into other options.
        void Add(string name, string? value)
        {
            if (!string.IsNullOrEmpty(value)) options.Add($"{name}=%{Encoding.UTF8.GetByteCount(value)}%{value}");
        }
    }
    public void Set(string property, string value)
    {
        lock (_gate)
            if (_ctx != 0) mpv_set_property_string(_ctx, property, value);
    }

    public string? Get(string property)
    {
        lock (_gate)
        {
            if (_ctx == 0) return null;
            var value = mpv_get_property_string(_ctx, property);
            if (value == 0) return null;
            try { return Marshal.PtrToStringUTF8(value); }
            finally { mpv_free(value); }
        }
    }

    public void Command(params string[] args)
    {
        var native = new nint[args.Length + 1];
        try
        {
            for (var i = 0; i < args.Length; i++) native[i] = Marshal.StringToCoTaskMemUTF8(args[i]);
            lock (_gate)
                if (_ctx != 0) mpv_command_async(_ctx, 0, native);
        }
        finally
        {
            foreach (var p in native) Marshal.FreeCoTaskMem(p);
        }
    }

    private void EventLoop()
    {
        while (!_stopping)
        {
            var e = Marshal.PtrToStructure<Event>(mpv_wait_event(_ctx, -1));
            switch (e.Id)
            {
                case EventShutdown:
                    return;
                case EventLogMessage:
                    var log = Marshal.PtrToStructure<EventLog>(e.Data);
                    Message?.Invoke(Marshal.PtrToStringUTF8(log.Level) ?? "",
                        $"{Marshal.PtrToStringUTF8(log.Prefix)}: {Marshal.PtrToStringUTF8(log.Text)?.TrimEnd()}");
                    break;
                case EventFileLoaded:
                    FileLoaded?.Invoke();
                    break;
                case EventEndFile:
                    // Other reasons (stop, replaced by the next channel, redirect) are not an end of playback.
                    var end = Marshal.PtrToStructure<EventEndFileData>(e.Data);
                    if (end.Reason == EndFileEof) Ended?.Invoke(null);
                    else if (end.Reason == EndFileError) Ended?.Invoke(ErrorText(end.Error));
                    break;
                case EventPropertyChange:
                    var p = Marshal.PtrToStructure<EventProperty>(e.Data);
                    var value = p.Format == FormatString ? Marshal.PtrToStringUTF8(Marshal.ReadIntPtr(p.Data)) : null;
                    PropertyChanged?.Invoke(Marshal.PtrToStringUTF8(p.Name)!, value);
                    break;
            }
        }
    }

    private static string ErrorText(int error) => Marshal.PtrToStringUTF8(mpv_error_string(error)) ?? $"error {error}";

    public void Dispose()
    {
        if (_ctx == 0 || _stopping) return;
        _stopping = true;
        mpv_wakeup(_ctx);
        _events.Join();
        lock (_gate)
        {
            mpv_terminate_destroy(_ctx);
            _ctx = 0;
        }
    }
}

