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

internal sealed class WpfShapeBuilder : ShapeBuilder
{
    private readonly StreamGeometry _geometry = new();
    private readonly StreamGeometryContext _into;

    public WpfShapeBuilder(bool evenOdd)
    {
        _geometry.FillRule = evenOdd ? FillRule.EvenOdd : FillRule.Nonzero;
        _into = _geometry.Open();
    }

    /// <summary>Whether the figure being made has its edges drawn by a pen.</summary>
    private bool _stroked = true;

    public override void Begin(LayoutPoint at, bool filled = true, bool closed = true, bool stroked = true)
    {
        _stroked = stroked;
        _into.BeginFigure(at.ToWpf(), filled, closed);
    }

    public override void LineTo(LayoutPoint to, bool? stroked = null, bool smooth = false) => _into.LineTo(to.ToWpf(), stroked ?? _stroked, smooth);

    public override void PolyLineTo(IReadOnlyList<LayoutPoint> points, bool? stroked = null, bool smooth = false) =>
        _into.PolyLineTo([.. points.Select(point => point.ToWpf())], stroked ?? _stroked, smooth);

    public override void BezierTo(LayoutPoint first, LayoutPoint second, LayoutPoint to, bool? stroked = null, bool smooth = false) =>
        _into.BezierTo(first.ToWpf(), second.ToWpf(), to.ToWpf(), stroked ?? _stroked, smooth);

    public override void QuadraticTo(LayoutPoint control, LayoutPoint to, bool? stroked = null, bool smooth = false) =>
        _into.QuadraticBezierTo(control.ToWpf(), to.ToWpf(), stroked ?? _stroked, smooth);

    public override void ArcTo(LayoutPoint to, double radiusX, double radiusY, double rotation, bool large, bool clockwise,
                               bool? stroked = null, bool smooth = false) =>
        _into.ArcTo(to.ToWpf(), new Size(radiusX, radiusY), rotation, large,
                    clockwise ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, stroked ?? _stroked, smooth);

    public override LayoutShape Close()
    {
        _into.Close();
        _geometry.Freeze();
        return WpfShape.Of(_geometry);
    }
}
