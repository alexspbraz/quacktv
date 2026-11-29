using QuackTV.Core.Localization;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using QuackTV.Core.ViewModels;
using QuackTV.Core.Storage;

namespace QuackTV.App.Controls;

/// <summary>Shared drawing for the timeline: programmes are painted, not built as elements, so rows stay cheap.</summary>
public abstract class TimelineElement : FrameworkElement
{
    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model), typeof(TimelineViewModel), typeof(TimelineElement),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ViewStartProperty = DependencyProperty.Register(
        nameof(ViewStart), typeof(DateTimeOffset), typeof(TimelineElement),
        new FrameworkPropertyMetadata(default(DateTimeOffset), FrameworkPropertyMetadataOptions.AffectsRender));

    public TimelineViewModel? Model { get => (TimelineViewModel?)GetValue(ModelProperty); set => SetValue(ModelProperty, value); }
    public DateTimeOffset ViewStart { get => (DateTimeOffset)GetValue(ViewStartProperty); set => SetValue(ViewStartProperty, value); }

    protected double X(DateTimeOffset time) => (time - ViewStart) / TimelineViewModel.Span * ActualWidth;

    protected DateTimeOffset TimeAt(double x) => ViewStart + TimelineViewModel.Span * (x / Math.Max(1, ActualWidth));

    protected Brush Theme(string key) => (Brush)FindResource(key);

    protected void DrawText(DrawingContext dc, string text, Brush brush, double x, double y, double width)
    {
        if (width < 12) return;
        var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 12, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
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
        if (x >= 0 && x <= ActualWidth) dc.DrawRectangle(Theme("AccentBrush"), null, new Rect(x, 0, 2, ActualHeight));
    }
}

/// <summary>Clock times above the grid, one every half hour.</summary>
public sealed class TimelineHeader : TimelineElement
{
    protected override void OnRender(DrawingContext dc)
    {
        for (var time = ViewStart; time < ViewStart + TimelineViewModel.Span; time += TimeSpan.FromMinutes(30))
        {
            var x = X(time);
            dc.DrawRectangle(Theme("HoverBrush"), null, new Rect(x, 0, 1, ActualHeight));
            DrawText(dc, time.ToLocalTime().ToString("t", CultureInfo.CurrentCulture), Theme("MutedTextBrush"), x + 6, 4, 80);
        }
        DrawNowLine(dc);
    }
}

/// <summary>One channel's programmes. The channel is the row's DataContext.</summary>
public sealed class TimelineRow : TimelineElement
{
    public static readonly DependencyProperty SelectedProperty = DependencyProperty.Register(
        nameof(Selected), typeof(Airing), typeof(TimelineRow),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsCurrentRowProperty = DependencyProperty.Register(
        nameof(IsCurrentRow), typeof(bool), typeof(TimelineRow),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public Airing? Selected { get => (Airing?)GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    public bool IsCurrentRow { get => (bool)GetValue(IsCurrentRowProperty); set => SetValue(IsCurrentRowProperty, value); }

    public TimelineRow() => DataContextChanged += (_, _) => InvalidateVisual(); // rows are recycled

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // clicks between programmes count too
        if (Model is null || DataContext is not ChannelRow row) return;
        var end = ViewStart + TimelineViewModel.Span;
        var now = Model.Now;
        var any = false;

        foreach (var programme in Model.Programmes(row.Key))
        {
            if (programme.Stop <= ViewStart || programme.Start >= end) continue;
            any = true;
            var left = Math.Max(0, X(programme.Start));
            var width = Math.Min(ActualWidth, X(programme.Stop)) - left - 2;
            if (width <= 0) continue;

            var onAir = programme.Start <= now && programme.Stop > now;
            var chosen = IsCurrentRow && Selected?.Start == programme.Start;
            var box = new Rect(left + 1, 1, width, ActualHeight - 2);
            dc.DrawRoundedRectangle(Theme("HoverBrush"), chosen ? new Pen(Theme("AccentBrush"), 2) : null, box, 4, 4);
            if (onAir) // the part already shown
                dc.DrawRectangle(Theme("AccentBrush"), null,
                    new Rect(box.Left + 2, box.Bottom - 4, Math.Max(0, Math.Min(box.Width - 4, X(now) - box.Left)), 2));
            DrawText(dc, programme.Title, onAir ? Theme("AccentBrush") : Theme("TextBrush"), box.Left + 6, (ActualHeight - 16) / 2, box.Width - 10);
        }

        if (!any) DrawText(dc, L.T("No guide"), Theme("MutedTextBrush"), 6, (ActualHeight - 16) / 2, ActualWidth - 10);
        DrawNowLine(dc);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e); // not handled: the list still selects the row and sees double clicks
        if (Model is { } model && DataContext is ChannelRow row) model.Select(row, TimeAt(e.GetPosition(this).X));
    }
}
