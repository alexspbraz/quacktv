using System.Globalization;
using QuackTV.Core.Localization;
using QuackTV.Core.Logging;
using QuackTV.Core.Storage;

namespace QuackTV.Core.ViewModels;

/// <summary>One reminder as a line of the list, with the name its Cancel button has for screen readers.</summary>
public sealed record ReminderLine(Reminder Reminder, string Text, string CancelName)
{
    public static IReadOnlyList<ReminderLine> All(Reminders reminders) => reminders.Pending.Select(r => new ReminderLine(r,
        // Two calls: in one pattern "t" would mean the AM/PM letter, not the short time.
        string.Create(CultureInfo.CurrentCulture, $"{r.Start.ToLocalTime():ddd} {r.Start.ToLocalTime():t}  {r.Title}  ({r.Channel})"),
        L.F("Cancel reminder for {0}", r.Title))).ToList();
}

/// <summary>
/// "Remind me" for programmes. They fire only while the app runs, one minute before the start; one whose time has gone
/// by is dropped.
/// </summary>
public sealed class Reminders
{
    private static readonly TimeSpan Notice = TimeSpan.FromMinutes(1);
    private readonly Library _library;
    private readonly Func<DateTimeOffset> _clock;
    private readonly IUiTimer _timer = UiPlatform.Current.Timer(TimeSpan.FromSeconds(5));
    // Said already. The row is deleted off the UI thread, and a reload can still see it while that waits.
    private readonly HashSet<(long, string, DateTimeOffset)> _fired = [];

    public Reminders(Library library, Func<DateTimeOffset>? clock = null)
    {
        (_library, _clock) = (library, clock ?? (() => DateTimeOffset.UtcNow));
        _timer.Tick += async () =>
        {
            try { await CheckAsync(); }
            catch (Exception ex) { Log.Warn($"reminders: {ex.Message}"); } // tried again in a few seconds
        };
    }

    /// <summary>The list changed.</summary>
    public event Action? Changed;
    /// <summary>A programme is about to start; raised once for each reminder.</summary>
    public event Action<Reminder>? Due;

    /// <summary>Soonest first.</summary>
    public IReadOnlyList<Reminder> Pending { get; private set; } = [];

    public void Start()
    {
        Reload();
        _timer.Start();
    }

    public void Reload()
    {
        Pending = _library.Reminders();
        Changed?.Invoke();
    }

    public bool CanSet(DateTimeOffset start) => start > _clock();

    public bool IsSet(long playlistId, string key, DateTimeOffset start) =>
        Pending.Any(r => r.PlaylistId == playlistId && r.Key == key && r.Start == start);

    public Task ToggleAsync(long playlistId, string key, DateTimeOffset start, string title)
    {
        var set = IsSet(playlistId, key, start);
        if (!set) _fired.Remove((playlistId, key, start));
        return WriteAsync(() =>
        {
            if (set) _library.RemoveReminder(playlistId, key, start);
            else _library.AddReminder(playlistId, key, start, title);
        });
    }

    public Task RemoveAsync(Reminder r) => WriteAsync(() => _library.RemoveReminder(r.PlaylistId, r.Key, r.Start));

    // Off the UI thread: a write waits while an import holds the database.
    private async Task WriteAsync(Action write)
    {
        await Task.Run(write);
        Reload();
    }

    public async Task CheckAsync()
    {
        var now = _clock();
        var due = Pending.Where(r => now >= r.Start - Notice).ToList();
        if (due.Count == 0) return;
        // Out of the list before anything waits, so the next tick cannot fire them again.
        Pending = Pending.Except(due).ToList();
        foreach (var r in due.Where(r => now < r.Start + Notice && _fired.Add((r.PlaylistId, r.Key, r.Start)))) Due?.Invoke(r);
        await WriteAsync(() =>
        {
            foreach (var r in due) _library.RemoveReminder(r.PlaylistId, r.Key, r.Start);
        });
    }
}
