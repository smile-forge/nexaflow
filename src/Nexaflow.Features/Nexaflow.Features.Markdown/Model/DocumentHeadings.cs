using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Prose;

namespace Nexaflow.Features.Markdown.Model;

/// <summary>A document's headings as words, for whoever reads about the document rather than the document itself — the assistant.</summary>
public static class DocumentHeadings
{
    /// <summary>
    /// The headings of <paramref name="markdown"/> as an indented outline of at most <paramref name="most"/> lines — each as its outline titles
    /// it, indented two spaces for each heading that holds it, and an ellipsis where there are more. Empty where it has none.
    /// </summary>
    public static string Indented(string markdown, int most = 30)
    {
        var outline = new StringBuilder();
        var shown = 0;

        foreach (var (_, _, titles) in ContentOutline.Of(MarkdownParser.Worked(markdown)).TitlePaths())
        {
            if (shown++ == most) { outline.Append("  …\n"); break; }
            outline.Append(' ', (titles.Count - 1) * 2).Append(titles[^1]).Append('\n');
        }

        return outline.ToString().TrimEnd('\n');
    }
}
