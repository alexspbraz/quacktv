namespace QuackTV.Core.ViewModels;

/// <summary>A timer that ticks on the interface thread.</summary>
public interface IUiTimer
{
    TimeSpan Interval { get; set; }
    bool IsEnabled { get; }
    event Action Tick;
    void Start();
    void Stop();
}

public sealed record FileKind(string Name, params string[] Patterns);

/// <summary>What the view models need from the interface toolkit. Each app sets <see cref="Current"/> before using them.</summary>
public abstract class UiPlatform
{
    private static UiPlatform? _current;

    public static UiPlatform Current
    {
        get => _current ?? throw new InvalidOperationException("UiPlatform.Current has not been set.");
        set => _current = value;
    }

    public abstract IUiTimer Timer(TimeSpan interval);

    /// <summary>Returns a way to run something later on the thread that is calling now.</summary>
    public abstract Action<Action> Poster();

    /// <returns>The chosen file, or null if the user cancelled.</returns>
    public abstract Task<string?> PickFileAsync(string title, params FileKind[] kinds);
}
