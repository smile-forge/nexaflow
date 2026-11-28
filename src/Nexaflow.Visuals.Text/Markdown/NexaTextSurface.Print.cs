using Nexaflow.Visuals.Common.Theming;
using Nexaflow.Markdown.Engine.Printing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Text.Painting;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Visuals.Text.Markdown;

public sealed partial class NexaTextSurface
{
    /// <summary>
    /// The document this surface shows, as something to print, called <paramref name="title"/>. It is laid out afresh for paper: the
    /// whole of it, at the width a sheet leaves, in the light palette paper is printed in, with the pictures, links and data this surface
    /// reads it with and the faces it is written in. The zoom, the theme and what is on screen have no say.
    /// </summary>
    public MarkdownPrint Printable(string title) =>
        new(title, Document.ToString(), Paper, Asked, Named);

    /// <summary>What paper is printed in: white, in this surface's faces, at the size a document is read at.</summary>
    private LayoutStyle Paper =>
        WpfStyles.Light with { TextFont = Drawn.TextFont, MonoFont = Drawn.MonoFont, TextSize = TextTypography.BaseFontSize };
}
