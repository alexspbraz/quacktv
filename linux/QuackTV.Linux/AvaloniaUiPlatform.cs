using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using QuackTV.Core.ViewModels;

namespace QuackTV.Linux;

/// <param name="owner">The window that file dialogs belong to.</param>
public sealed class AvaloniaUiPlatform(Func<TopLevel?> owner) : UiPlatform
{
    public override IUiTimer Timer(TimeSpan interval) => new AvaloniaTimer(interval);

    public override Action<Action> Poster() => action => Dispatcher.UIThread.Post(action);

    public override async Task<string?> PickFileAsync(string title, params FileKind[] kinds)
    {
        if (owner() is not { } window) return null;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            FileTypeFilter = kinds.Length == 0 ? null
                : kinds.Select(k => new FilePickerFileType(k.Name) { Patterns = k.Patterns.Select(p => p == "*.*" ? "*" : p).ToArray() }).ToArray(),
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    private sealed class AvaloniaTimer : IUiTimer
    {
        private readonly DispatcherTimer _timer = new();

        public AvaloniaTimer(TimeSpan interval)
        {
            _timer.Interval = interval;
            _timer.Tick += (_, _) => Tick?.Invoke();
        }

        public TimeSpan Interval { get => _timer.Interval; set => _timer.Interval = value; }
        public bool IsEnabled => _timer.IsEnabled;
        public event Action? Tick;
        public void Start() => _timer.Start();
        public void Stop() => _timer.Stop();
    }
}
