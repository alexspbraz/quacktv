using System.Windows.Threading;
using QuackTV.App;
using QuackTV.Core.Settings;
using QuackTV.Core.ViewModels;

namespace QuackTV.Tests;

public sealed class NoAudioTests
{
    // The real engine, headless, pointed at a sound device that does not exist.
    [Fact]
    public void A_missing_audio_device_is_named_instead_of_reconnecting()
    {
        var wav = Path.Combine(Directory.CreateTempSubdirectory().FullName, "a.wav");
        TestAudio.WriteSilence(wav, seconds: 30);
        Exception? failure = null;
        var status = "";
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    using var player = new PlayerViewModel(() => 0, new AppSettings(), () => { }, () => { })
                    {
                        EngineOverrides = new Dictionary<string, string>
                        {
                            ["vo"] = "null", ["ao"] = "wasapi", ["audio-device"] = "wasapi/{00000000-0000-0000-0000-000000000000}",
                        },
                    };
                    player.OpenAddress(wav);
                    for (var i = 0; i < 200 && !player.Status.Contains("audio device"); i++) await Task.Delay(50);
                    status = player.Status;
                }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        Assert.Contains("audio device", status);
    }
}
