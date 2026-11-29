using System.Runtime.CompilerServices;
using QuackTV.Core.ViewModels;

namespace QuackTV.Tests;

/// <summary>No interface thread: timers never fire, as in a test that pumps no messages.</summary>
internal sealed class TestPlatform : UiPlatform
{
    [ModuleInitializer]
    public static void Use() => Current = new TestPlatform();

    public override IUiTimer Timer(TimeSpan interval) => new Still { Interval = interval };
    public override Action<Action> Poster() => action => action();
    public override Task<string?> PickFileAsync(string title, params FileKind[] kinds) => Task.FromResult<string?>(null);

    private sealed class Still : IUiTimer
    {
        public TimeSpan Interval { get; set; }
        public bool IsEnabled { get; private set; }
        public event Action Tick { add { } remove { } }
        public void Start() => IsEnabled = true;
        public void Stop() => IsEnabled = false;
    }
}
