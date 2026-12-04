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

/// <summary>One line set by WPF's type engine, asked where its letters stand.</summary>
internal sealed class WpfLine(System.Windows.Media.TextFormatting.TextLine line) : ShapedLine
{
    public override double Height => line.Height;

    public override LayoutRect Letter(int index)
    {
        var bounds = Rect.Empty;
        foreach (var piece in line.GetTextBounds(index, 1))
        {
            var box = piece.Rectangle;
            if (box.IsEmpty || box.Width <= 0 || box.Height <= 0) continue;
            bounds = bounds.IsEmpty ? box : Rect.Union(bounds, box);
        }

        return bounds.ToLayout();
    }

    public override void Dispose() => line.Dispose();
}
