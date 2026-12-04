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

/// <summary>A line on its own: left to right, unwrapped, the first of its paragraph.</summary>
internal sealed class LineSetting(TextRunProperties run) : TextParagraphProperties
{


    public override FlowDirection FlowDirection => FlowDirection.LeftToRight;
    public override TextAlignment TextAlignment => TextAlignment.Left;
    public override double LineHeight => 0;
    public override bool FirstLineInParagraph => true;
    public override TextRunProperties DefaultTextRunProperties => run;
    public override TextWrapping TextWrapping => TextWrapping.NoWrap;
    public override TextMarkerProperties? TextMarkerProperties => null;
    public override double Indent => 0;
    public override double DefaultIncrementalTab => 4 * run.FontRenderingEmSize;
}
