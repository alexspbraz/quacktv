using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using QuackTV.Core.Logging;
using QuackTV.Core.Playback;

namespace QuackTV.App.Drm;

/// <summary>
/// The player for licensed streams: Shaka Player in WebView2, using the protection module of Microsoft's runtime.
/// Nothing is started until a protected channel is played, and it is shut down again after a minute unused,
/// so it costs normal playback nothing.
/// </summary>
public sealed class ProtectedView : ContentControl, IProtectedPlayer
{
    private const string Origin = "https://quacktv.drm/";
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromMinutes(1) };
    private WebView2? _web;
    private bool _ready;
    private string? _pending;
    private int _load;

    public ProtectedView()
    {
        Focusable = false;
        _idle.Tick += (_, _) => Close();
    }

    /// <summary>Where the runtime keeps its profile; set before the first playback.</summary>
    public string DataFolder { get; set; } = "";

    public event Action<ProtectedState>? State;

    public void Play(DrmSettings drm, string url, double volume, bool muted)
    {
        _idle.Stop();
        _load++;
        if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            // Raised later: the caller is still setting itself up.
            Dispatcher.BeginInvoke(() => State?.Invoke(new ProtectedState("error", Code: "insecure")));
            return;
        }
        var message = JsonSerializer.Serialize(new
        {
            cmd = "load", load = _load, system = drm.System, license = drm.License, headers = drm.HeaderValues(), url,
            volume = volume / 100, muted,
        });
        if (_ready) Post(message);
        else
        {
            _pending = message;
            if (_web is null) _ = StartAsync();
        }
    }

    public void SetPaused(bool paused) => Send(new { cmd = "pause", value = paused });
    public void SetVolume(double volume, bool muted) => Send(new { cmd = "volume", volume = volume / 100, muted });
    public void Seek(double seconds) => Send(new { cmd = "seek", value = seconds });

    public void Stop()
    {
        _pending = null;
        _load++;
        Send(new { cmd = "stop", load = _load });
        _idle.Start();
    }

    /// <summary>Shuts the runtime down.</summary>
    public void Close()
    {
        _idle.Stop();
        _ready = false;
        _pending = null;
        Content = null;
        _web?.Dispose();
        _web = null;
    }

    private void Send(object message)
    {
        if (_ready) Post(JsonSerializer.Serialize(message));
    }

    private void Post(string json) => _web?.CoreWebView2?.PostWebMessageAsJson(json);

    private async Task StartAsync()
    {
        var web = _web = new WebView2 { Focusable = false, DefaultBackgroundColor = System.Drawing.Color.Black };
        Content = web;
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, DataFolder,
                new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
            await web.EnsureCoreWebView2Async(environment);
            if (web != _web) return;
            var core = web.CoreWebView2;
            var settings = core.Settings;
            settings.AreDevToolsEnabled = settings.AreDefaultContextMenusEnabled = settings.AreBrowserAcceleratorKeysEnabled =
                settings.IsStatusBarEnabled = settings.IsZoomControlEnabled = settings.IsPasswordAutosaveEnabled =
                settings.IsGeneralAutofillEnabled = false;
            // Only the page shipped with the app ever runs here.
            core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Origin, StringComparison.Ordinal);
            core.NewWindowRequested += (_, e) => e.Handled = true;
            core.SetVirtualHostNameToFolderMapping("quacktv.drm", Path.Combine(AppContext.BaseDirectory, "Drm"),
                CoreWebView2HostResourceAccessKind.DenyCors);
            core.WebMessageReceived += OnMessage;
            core.ProcessFailed += (_, _) =>
            {
                Close();
                State?.Invoke(new ProtectedState("error", Code: "other"));
            };
            core.Navigate(Origin + "player.html");
        }
        catch (Exception ex) when (ex is WebView2RuntimeNotFoundException or InvalidOperationException
            or System.Runtime.InteropServices.COMException or UnauthorizedAccessException or DllNotFoundException)
        {
            Log.Error($"protected player: {ex.GetType().Name}: {ex.Message}");
            var missing = ex is WebView2RuntimeNotFoundException;
            Close();
            State?.Invoke(new ProtectedState("error", Code: missing ? "runtime" : "other"));
        }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!e.Source.StartsWith(Origin, StringComparison.Ordinal)) return;
        using var message = JsonDocument.Parse(e.WebMessageAsJson);
        var root = message.RootElement;
        var kind = root.GetProperty("kind").GetString()!;
        if (kind == "ready")
        {
            _ready = true;
            if (_pending is { } pending) Post(pending);
            _pending = null;
            return;
        }
        if (root.GetProperty("load").GetInt32() != _load) return; // about a stream already left
        State?.Invoke(new ProtectedState(kind, root.GetProperty("position").GetDouble(), root.GetProperty("duration").GetDouble(),
            root.GetProperty("code").GetString()));
    }
}
