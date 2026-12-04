using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.TextFormatting;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Text.Surface;
using Nexaflow.Visuals.Text.Fonts;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Icons;

namespace Nexaflow.Visuals.Text.Painting;

/// <summary>
/// A pen, built and frozen the first time it is painted — not when it is laid, since most of what is laid is never on screen —
/// with its own ink where it has one, and otherwise for the last ink it was handed, which is the theme's and hardly ever changes.
/// </summary>
public sealed class WpfStroke : LayoutStroke
{
    private readonly WpfInk? _ink;
    private readonly double _thickness;
    private readonly DoubleCollection? _dashes;
    private readonly StrokeEnds? _ends;
    private (Brush Ink, Pen Pen)? _built;

    public WpfStroke(WpfInk? ink, double thickness, DoubleCollection? dashes, StrokeEnds? ends)
    {
        _ink = ink;
        _thickness = thickness;
        _dashes = dashes;
        _ends = ends;
    }

    public override LayoutInk? Ink => _ink;

    public override double Thickness => _thickness;

    /// <summary>The dashes it is broken into, or null for a solid line.</summary>
    public DoubleCollection? Dashes => _dashes;

    /// <summary>The pen it strokes with where it is handed <paramref name="fallback"/> for an ink it has none of.</summary>
    public Pen PenFor(Brush fallback)
    {
        var ink = _ink?.Brush ?? fallback;
        if (_built is { } built && ReferenceEquals(built.Ink, ink)) return built.Pen;

        var pen = Built(ink);
        _built = (ink, pen);
        return pen;
    }

    private Pen Built(Brush ink)
    {
        var pen = new Pen(ink, _thickness);

        if (_ends is { } ends)
        {
            pen.StartLineCap = (PenLineCap)ends.StartCap;
            pen.EndLineCap = (PenLineCap)ends.EndCap;
            pen.DashCap = (PenLineCap)ends.DashCap;
            pen.LineJoin = (PenLineJoin)ends.Join;
            pen.MiterLimit = ends.MiterLimit;
        }

        if (_dashes is { Count: > 0 }) pen.DashStyle = new DashStyle(_dashes, _ends?.DashOffset ?? 0);
        pen.Freeze();

        return pen;
    }

    /// <summary>How its ends, corners and dashes are drawn, or null for a pen's own defaults.</summary>
    public StrokeEnds? Ends => _ends;
}
