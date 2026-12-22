using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// A table as laid: the widths of its grid's columns, the narrowest each can be set where it fits them to what they hold, where it stands across its
/// room, how far past where a floating one is offset to it starts, and how wide it is, its rows one under another and how tall it is altogether —
/// laid for a reader who can or cannot write in it — and whether every row stands among the table's own children, held by nothing inside it.
/// </summary>
internal sealed record DocxTableLaid(double[] Columns, double[] Least, double X0, double PastOffset, double TableWidth, IReadOnlyList<DocxRowLaid> Rows, double Height, bool ReadOnly, bool Direct);
