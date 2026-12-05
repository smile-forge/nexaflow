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

/// <summary>The renderer-free layout's values said in WPF's terms, and back.</summary>
public static class WpfLayout
{
    public static Rect ToWpf(this LayoutRect rect) => rect.IsEmpty ? Rect.Empty : new Rect(rect.X, rect.Y, rect.Width, rect.Height);

    public static LayoutRect ToLayout(this Rect rect) => rect.IsEmpty ? LayoutRect.Empty : new LayoutRect(rect.X, rect.Y, rect.Width, rect.Height);

    public static Size ToWpf(this LayoutSize size) => new(size.Width, size.Height);

    public static LayoutSize ToLayout(this Size size) => new(size.Width, size.Height);

    public static Point ToWpf(this LayoutPoint point) => new(point.X, point.Y);

    public static LayoutPoint ToLayout(this Point point) => new(point.X, point.Y);

    public static LayoutMatrix ToLayout(this Matrix matrix) =>
        new(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.OffsetX, matrix.OffsetY);

    public static Matrix ToWpf(this LayoutMatrix matrix) =>
        new(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.OffsetX, matrix.OffsetY);
}
