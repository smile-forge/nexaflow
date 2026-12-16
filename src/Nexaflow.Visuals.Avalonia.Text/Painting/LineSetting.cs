using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// How a run of words is set into lines, as WPF sets a formatted text: left to right, broken between words where it is given
/// room and running over where a word is wider than that, a tab four ems on from the last — each letter followed by
/// <paramref name="letterSpacing"/> more room, where it is given any.
/// </summary>
internal sealed class LineSetting(TextRunProperties run, TextAlignment alignment, TextWrapping wrapping, double letterSpacing = 0) : TextParagraphProperties
{
    public override FlowDirection FlowDirection => FlowDirection.LeftToRight;

    public override TextAlignment TextAlignment => alignment;

    public override double LineHeight => double.NaN;

    public override bool FirstLineInParagraph => true;

    public override TextRunProperties DefaultTextRunProperties => run;

    public override TextWrapping TextWrapping => wrapping;

    public override double Indent => 0;

    public override double DefaultIncrementalTab => 4 * run.FontRenderingEmSize;

    public override double LetterSpacing => letterSpacing;
}
