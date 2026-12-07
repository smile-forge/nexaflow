using System.ComponentModel;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

using Nexaflow.Features.Logs.ViewModels;
using Nexaflow.Localization;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Logs.Views;

/// <summary>
/// A thin margin beside the log where a press picks a whole line out, or lets it go: a bar beside each line picked out, a lighter one beside
/// the line under the pointer. The lines are the page's (<see cref="Log"/>), numbered as lines of the whole log, so a line stays picked out
/// whatever is read in before it or however a window onto a long log moves.
/// </summary>
public sealed class LineSelectionMargin : ContentMargin
{
    /// <summary>How wide it stands.</summary>
    private const double Wide = 14;

    /// <summary>The page whose lines are picked out here.</summary>
    public static readonly StyledProperty<LogViewModel?> LogProperty = AvaloniaProperty.Register<LineSelectionMargin, LogViewModel?>(nameof(Log));

    /// <summary>The line under the pointer, numbered as a line of the whole log — or null, where it is over none.</summary>
    private long? _hovered;

    public LineSelectionMargin()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(this, Str.Get("Logs.Margin.SelectLineTip"));

        // Its colours are the theme's, so a theme switch redraws it in the new ones.
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public LogViewModel? Log
    {
        get => GetValue(LogProperty);
        set => SetValue(LogProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != LogProperty) return;

        if (change.OldValue is LogViewModel before) before.PropertyChanged -= OnLogChanged;
        if (change.NewValue is LogViewModel now) now.PropertyChanged += OnLogChanged;
        InvalidateVisual();
    }

    /// <summary>The lines picked out changed, or a window onto a long log moved, which numbers the lines on the page anew.</summary>
    private void OnLogChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LogViewModel.SelectedLineNumbers) or nameof(LogViewModel.FirstLineNumber)) InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(Wide, 0);

    protected override void Draw(DrawingContext drawing, IReadOnlyList<ShownLine> lines)
    {
        // The whole of it takes a press, whatever is drawn on it.
        drawing.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (Log is not { } log) return;

        var (picked, hover) = (Themed("Log.Selection"), Themed("Log.SelectionHover"));

        foreach (var line in lines)
        {
            var number = Numbered(log, line);
            var brush = log.IsLineSelected(number) ? picked : number == _hovered ? hover : null;

            if (brush is not null) drawing.FillRectangle(brush, new Rect(1, line.Top, Math.Max(0, Bounds.Width - 2), line.Height));
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        var hovered = Log is { } log && LineAt(e.GetPosition(this).Y) is { } line ? Numbered(log, line) : (long?)null;
        if (hovered == _hovered) return;

        _hovered = hovered;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);

        _hovered = null;
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || Log is not { } log || LineAt(e.GetPosition(this).Y) is not { } line) return;

        log.ToggleLineSelection(Numbered(log, line));
        e.Handled = true;
    }

    /// <summary><paramref name="line"/>, a line on the page, numbered as a line of the whole log from one.</summary>
    private static long Numbered(LogViewModel log, ShownLine line) => log.FirstLineNumber - 1 + line.Number;

    /// <summary>The theme's brush under <paramref name="key"/>, resolved where it is drawn — or none, where the theme has none.</summary>
    private IBrush? Themed(string key) => this.TryFindResource(key, ActualThemeVariant, out var value) ? value as IBrush : null;
}
