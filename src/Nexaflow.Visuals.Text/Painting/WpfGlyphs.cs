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

/// <summary>Glyphs a typesetter placed, as WPF holds them and as a renderer-free layout does — one object.</summary>
public sealed class WpfGlyphs(GlyphTypeface face, double size, Point origin, IList<ushort> indices, IList<double> advances,
                                IList<Point>? offsets)
    : GlyphRun(face, 0, false, size, (float)WpfMedium.Density, indices, origin, advances, offsets, null, null, null, null, null),
      IShapedGlyphs
{
    public LayoutRect Covers => Rect.Offset(ComputeInkBoundingBox(), BaselineOrigin.X, BaselineOrigin.Y).ToLayout();
}
