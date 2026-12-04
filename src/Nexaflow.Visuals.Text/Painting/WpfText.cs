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

/// <summary>A run of words WPF set, and a run of words a renderer-free layout holds — one object, not two.</summary>
public sealed class WpfText(string text, CultureInfo culture, Typeface face, double size, Brush ink)
    : FormattedText(text, culture, FlowDirection.LeftToRight, face, size, ink, WpfMedium.Density), IShapedText
{
    public double WidthWithSpace => WidthIncludingTrailingWhitespace;

    public double Overhang => OverhangAfter;

    public double Room => MaxTextWidth;

    /// <inheritdoc/>
    /// <remarks>WPF breaks lines only between words, and sets a word wider than the room it is given with an ellipsis.</remarks>
    public bool CutShort => MaxTextWidth > 0 && MinWidth > MaxTextWidth + 0.01;

    public LayoutAlign Align => TextAlignment switch
    {
        TextAlignment.Right => LayoutAlign.Right,
        TextAlignment.Center => LayoutAlign.Centre,
        TextAlignment.Justify => LayoutAlign.Justify,
        _ => LayoutAlign.Left,
    };

    public void Bound(double room, LayoutAlign align)
    {
        if (double.IsFinite(room))
        {
            var most = Math.Max(1, room);
            if (MaxTextWidth != most) MaxTextWidth = most;
        }

        var wpf = align switch
        {
            LayoutAlign.Right => TextAlignment.Right,
            LayoutAlign.Centre => TextAlignment.Center,
            LayoutAlign.Justify => TextAlignment.Justify,
            _ => TextAlignment.Left,
        };

        if (TextAlignment != wpf) TextAlignment = wpf;
    }

    public LayoutRect Covers(LayoutPoint at, int from, int count) =>
        BuildHighlightGeometry(at.ToWpf(), from, count) is { } shape ? shape.Bounds.ToLayout() : LayoutRect.Empty;
}
