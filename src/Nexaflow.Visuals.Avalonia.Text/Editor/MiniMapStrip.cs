using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nexaflow.Visuals.Avalonia.Text.Editor;

/// <summary>
/// A thin vertical strip drawn to the right of a text surface showing the proportional positions of search matches as tick marks (like the
/// Visual Studio scrollbar map). Shared by the Text viewer, the code/text editor and the markdown editor — each feeds it normalised (0–1) match
/// positions via <see cref="Marks"/>.
/// </summary>
public sealed class MiniMapStrip : Control
{
    public static readonly StyledProperty<IBrush?> BackgroundProperty = AvaloniaProperty.Register<MiniMapStrip, IBrush?>(nameof(Background));

    public static readonly StyledProperty<IReadOnlyList<double>?> MarksProperty = AvaloniaProperty.Register<MiniMapStrip, IReadOnlyList<double>?>(nameof(Marks));

    /// <summary>Top inset keeps tick marks within the vertical scrollbar's thumb-travel region.</summary>
    private const double TopPadding = 8.0;

    /// <summary>
    /// Bottom inset in device-independent pixels. Increase by the horizontal scrollbar height when it becomes visible so tick marks stay within
    /// the thumb-travel region.
    /// </summary>
    public static readonly StyledProperty<double> BottomPaddingProperty = AvaloniaProperty.Register<MiniMapStrip, double>(nameof(BottomPadding), TopPadding);

    static MiniMapStrip() => AffectsRender<MiniMapStrip>(BackgroundProperty, MarksProperty, BottomPaddingProperty);

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IReadOnlyList<double>? Marks
    {
        get => GetValue(MarksProperty);
        set => SetValue(MarksProperty, value);
    }

    public double BottomPadding
    {
        get => GetValue(BottomPaddingProperty);
        set => SetValue(BottomPaddingProperty, value);
    }

    /// <summary>What a tick is drawn in: the theme's <c>Search.Mark</c>, which every theme defines — missing, the theme is broken, and says so.</summary>
    private IBrush TickBrush =>
        _tick ??= this.TryFindResource("Search.Mark", ActualThemeVariant, out var mark) && mark is IBrush brush
            ? brush
            : throw new InvalidOperationException("the theme has no Search.Mark brush");

    private IBrush? _tick;

    public override void Render(DrawingContext dc)
    {
        base.Render(dc);
        if (Background is { } background) dc.FillRectangle(background, new Rect(Bounds.Size));

        var marks = Marks;
        if (marks is null || marks.Count == 0) return;

        var bottom = BottomPadding;
        var h = Bounds.Height - TopPadding - bottom;
        var w = Bounds.Width;
        foreach (var mark in marks)
        {
            var y = TopPadding + (mark * h);
            dc.FillRectangle(TickBrush, new Rect(0, Math.Clamp(y - 1, TopPadding, TopPadding + h - 2), w, 2));
        }
    }
}
