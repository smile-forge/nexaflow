using System.Globalization;
using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Pdf;

/// <summary>A colour as painting holds it: its space, its components, and the pattern it paints with where its space is a pattern's.</summary>
internal sealed record Colouring(PdfColourSpace Space, double[] Values, ContentNode? Pattern)
{
    /// <summary>The colour a space starts at, set by choosing it.</summary>
    public static Colouring In(PdfColourSpace space) => new(space, space.Initial, null);
}
