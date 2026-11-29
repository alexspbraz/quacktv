using System.Windows.Threading;
using Microsoft.Win32;
using QuackTV.Core.ViewModels;

namespace QuackTV.App;

public sealed class WpfUiPlatform : UiPlatform
{
    public override IUiTimer Timer(TimeSpan interval) => new WpfTimer(interval);

    public override Action<Action> Poster()
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        return action => dispatcher.BeginInvoke(action);
    }

    public override Task<string?> PickFileAsync(string title, params FileKind[] kinds)
    {
        var dialog = new OpenFileDialog { Title = title };
        if (kinds.Length > 0)
            dialog.Filter = string.Join('|', kinds.Select(k => $"{k.Name}|{string.Join(';', k.Patterns)}"));
        return Task.FromResult(dialog.ShowDialog() == true ? dialog.FileName : null);
    }

    private sealed class WpfTimer : IUiTimer
    {
        private readonly DispatcherTimer _timer;

        public WpfTimer(TimeSpan interval)
        {
            _timer = new DispatcherTimer { Interval = interval };
            _timer.Tick += (_, _) => Tick?.Invoke();
        }

        public TimeSpan Interval { get => _timer.Interval; set => _timer.Interval = value; }
        public bool IsEnabled => _timer.IsEnabled;
        public event Action? Tick;
        public void Start() => _timer.Start();
        public void Stop() => _timer.Stop();
    }
}
