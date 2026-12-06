using System.Net;
using System.Net.Sockets;
using System.Windows.Threading;
using QuackTV.Core.Playlists;
using QuackTV.Core.Settings;
using QuackTV.Core.ViewModels;

namespace QuackTV.Tests;

/// <summary>
/// The real engine with a real renderer (a small window that takes no focus), on a stream whose picture stops after
/// 7 seconds while the sound goes on. fixtures\picture-freezes.ts: 160x120 test pattern with a sine tone, the video
/// bytes broken from frame 70 on with ffmpeg's `noise` bitstream filter, so data keeps arriving but no picture comes out.
/// </summary>
public sealed class FreezeRecoveryTests
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "fixtures", "picture-freezes.ts");

    [Fact]
    public void A_picture_that_freezes_while_the_sound_goes_on_is_loaded_again() =>
        Assert.True(RequestsAfter(new AppSettings(), TimeSpan.FromSeconds(40), stopAt: 2) >= 2);

    [Fact]
    public void With_automatic_reconnect_off_it_is_left_alone() =>
        Assert.Equal(1, RequestsAfter(new AppSettings { AutoReconnect = false }, TimeSpan.FromSeconds(22), stopAt: int.MaxValue));

    /// <returns>How many times the stream was asked for, once <paramref name="stopAt"/> is reached or the time is up.</returns>
    private static int RequestsAfter(AppSettings settings, TimeSpan wait, int stopAt)
    {
        var data = File.ReadAllBytes(Fixture);
        var port = ((IPEndPoint)new Func<EndPoint>(() => { var t = new TcpListener(IPAddress.Loopback, 0); t.Start(); var e = t.LocalEndpoint; t.Stop(); return e; })()).Port;
        using var http = new HttpListener();
        http.Prefixes.Add($"http://127.0.0.1:{port}/");
        http.Start();
        var requests = 0;
        _ = Task.Run(async () =>
        {
            try
            {
                while (true)
                {
                    var context = await http.GetContextAsync();
                    Interlocked.Increment(ref requests);
                    _ = Task.Run(() =>
                    {
                        try
                        {
                            context.Response.ContentType = "video/mp2t";
                            context.Response.ContentLength64 = data.Length;
                            context.Response.OutputStream.Write(data);
                            context.Response.Close();
                        }
                        catch (Exception ex) when (ex is HttpListenerException or IOException or ObjectDisposedException) { }
                    });
                }
            }
            catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException) { }
        });

        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                using (var player = new PlayerViewModel(() => 0, settings, () => { }, () => { })
                {
                    EngineOverrides = new Dictionary<string, string>
                    {
                        ["force-window"] = "yes", ["ao"] = "null", ["geometry"] = "240x180-0-0", ["focus-on"] = "never",
                    },
                })
                {
                    player.Play(new ChannelEntry("x", $"http://127.0.0.1:{port}/live"));
                    var until = DateTime.UtcNow + wait;
                    while (DateTime.UtcNow < until && Volatile.Read(ref requests) < stopAt) await Task.Delay(250);
                }
                dispatcher.InvokeShutdown();
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        return Volatile.Read(ref requests);
    }
}
