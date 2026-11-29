using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using QuackTV.Core.Localization;
using QuackTV.Core.Storage;
using QuackTV.Core.ViewModels;

namespace QuackTV.Linux;

/// <summary>Shared drawing for the timeline: programmes are painted, not built as elements, so rows stay cheap.</summary>
public abstract class TimelineElement : Control
{
    public static readonly StyledProperty<TimelineViewModel?> ModelProperty =
        AvaloniaProperty.Register<TimelineElement, TimelineViewModel?>(nameof(Model));
    public static readonly StyledProperty<DateTimeOffset> ViewStartProperty =
        AvaloniaProperty.Register<TimelineElement, DateTimeOffset>(nameof(ViewStart));

    static TimelineElement() => AffectsRender<TimelineElement>(ModelProperty, ViewStartProperty);

    public TimelineViewModel? Model { get => GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public DateTimeOffset ViewStart { get => GetValue(ViewStartProperty); set => SetValue(ViewStartProperty, value); }

    protected double X(DateTimeOffset time) => (time - ViewStart) / TimelineViewModel.Span * Bounds.Width;

    protected DateTimeOffset TimeAt(double x) => ViewStart + TimelineViewModel.Span * (x / Math.Max(1, Bounds.Width));

    protected IBrush Colour(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Gray;

    protected static void DrawText(DrawingContext dc, string text, IBrush brush, double x, double y, double width)
    {
        if (width < 12) return;
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Typeface.Default, 12, brush)
        {
            MaxTextWidth = width,
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
        };
        dc.DrawText(formatted, new Point(x, y));
    }

    protected void DrawNowLine(DrawingContext dc)
    {
        var x = Model is null ? -1 : X(Model.Now);
        if (x >= 0 && x <= Bounds.Width) dc.DrawRectangle(Colour("GuideAccentBrush"), null, new Rect(x, 0, 2, Bounds.Height));
    }
}

/// <summary>Clock times above the grid, one every half hour.</summary>
public sealed class TimelineHeader : TimelineElement
{
    public override void Render(DrawingContext dc)
    {
        for (var time = ViewStart; time < ViewStart + TimelineViewModel.Span; time += TimeSpan.FromMinutes(30))
        {
            var x = X(time);
            dc.DrawRectangle(Colour("GuideTileBrush"), null, new Rect(x, 0, 1, Bounds.Height));
            DrawText(dc, time.ToLocalTime().ToString("t", CultureInfo.CurrentCulture), Colour("GuideMutedBrush"), x + 6, 4, 80);
        }
        DrawNowLine(dc);
    }
}

/// <summary>One channel's programmes. The channel is the row's DataContext.</summary>
public sealed class TimelineRow : TimelineElement
{
    public static readonly StyledProperty<Airing?> SelectedProperty = AvaloniaProperty.Register<TimelineRow, Airing?>(nameof(Selected));
    public static readonly StyledProperty<bool> IsCurrentRowProperty = AvaloniaProperty.Register<TimelineRow, bool>(nameof(IsCurrentRow));

    static TimelineRow() => AffectsRender<TimelineRow>(SelectedProperty, IsCurrentRowProperty);

    public Airing? Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    public bool IsCurrentRow { get => GetValue(IsCurrentRowProperty); set => SetValue(IsCurrentRowProperty, value); }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        InvalidateVisual(); // rows are recycled
    }

    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size)); // clicks between programmes count too
        if (Model is null || DataContext is not ChannelRow row) return;
        var (end, now, height) = (ViewStart + TimelineViewModel.Span, Model.Now, Bounds.Height);
        var any = false;

        foreach (var programme in Model.Programmes(row.Key))
        {
            if (programme.Stop <= ViewStart || programme.Start >= end) continue;
            any = true;
            var left = Math.Max(0, X(programme.Start));
            var width = Math.Min(Bounds.Width, X(programme.Stop)) - left - 2;
            if (width <= 0) continue;

            var onAir = programme.Start <= now && programme.Stop > now;
            var chosen = IsCurrentRow && Selected?.Start == programme.Start;
            var box = new Rect(left + 1, 1, width, height - 2);
            dc.DrawRectangle(Colour("GuideTileBrush"), chosen ? new Pen(Colour("GuideAccentBrush"), 2) : null, box, 4, 4);
            if (onAir) // the part already shown
                dc.DrawRectangle(Colour("GuideAccentBrush"), null,
                    new Rect(box.Left + 2, box.Bottom - 4, Math.Max(0, Math.Min(box.Width - 4, X(now) - box.Left)), 2));
            DrawText(dc, programme.Title, Colour(onAir ? "GuideAccentBrush" : "GuideTextBrush"), box.Left + 6, (height - 16) / 2, box.Width - 10);
        }

        if (!any) DrawText(dc, L.T("No guide"), Colour("GuideMutedBrush"), 6, (height - 16) / 2, Bounds.Width - 10);
        DrawNowLine(dc);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e); // not handled: the list still selects the row and sees double taps
        if (Model is { } model && DataContext is ChannelRow row) model.Select(row, TimeAt(e.GetPosition(this).X));
    }
}
