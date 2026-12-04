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

/// <summary>An ink, as the brush WPF paints it with.</summary>
public sealed class WpfInk(Brush brush) : LayoutInk
{
    public Brush Brush { get; } = brush;

    public override LayoutColor Color => Brush is SolidColorBrush { Color: var color }
        ? new LayoutColor(color.A, color.R, color.G, color.B)
        : default;

    public override bool Solid => Brush is SolidColorBrush;
}
