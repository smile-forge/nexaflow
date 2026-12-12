using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>One line of a paragraph as laid: its own tree, how tall it is and where its baseline stands, and whether a page or a column ends after it.</summary>
/// <param name="Breaks"><c>page</c> or <c>column</c> where a break written on the line ends what it stands in after it; else null.</param>
internal sealed record DocxLine(LayoutTree Tree, double Height, double Baseline, string? Breaks);
