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

/// <summary>An outline, as the frozen geometry WPF draws.</summary>
public sealed class WpfShape : LayoutShape
{
    private WpfShape(Geometry geometry) => Geometry = geometry;

    /// <summary>An outline the medium has just made, frozen where it stands — nobody else holds it, so there is nothing to copy.</summary>
    public static WpfShape Of(Geometry geometry)
    {
        if (!geometry.IsFrozen) geometry.Freeze();
        return new(geometry);
    }

    public Geometry Geometry { get; }

    public override LayoutRect Bounds => Geometry.Bounds.ToLayout();

    public override bool Contains(LayoutPoint point) => Geometry.FillContains(point.ToWpf());

    public override bool Touches(LayoutRect area) =>
        Geometry.FillContainsWithDetail(new RectangleGeometry(area.ToWpf())) != IntersectionDetail.Empty;
}
