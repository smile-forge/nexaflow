using System.Globalization;
using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Pdf;

/// <summary>Which of the kinds of colour space a space is, as far as painting needs to know.</summary>
internal enum PdfColourSpaceKind
{
    Gray,
    Rgb,
    Cmyk,
    Pattern,
    Other,
}
