using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// One row of a table as laid: where it stands among the table's own children (-1 for one held by something inside the table), the row as the reading
/// it was laid from had it and the table holding it there, its cells, how tall it is, and the row drawn — each part it names found again in the row as
/// it now reads only when it is put down (<see cref="MountIn"/>).
/// </summary>
internal sealed record DocxRowLaid(int At, ContentPart Part, ContentPart LaidIn, IReadOnlyList<DocxBlockLaying.LaidCell> Cells, double Height, LayoutTree Tree)
{
    /// <summary>The row drawn, put down in <paramref name="table"/> — the table as it now reads — its parts found again there when asked after.</summary>
    public LayoutMount MountIn(ContentPart table) =>
        ReferenceEquals(this.LaidIn, table) ? new LayoutMount(this.Tree)
        : this.At >= 0 ? new LayoutMount(this.Tree, this.Part, table.ChildAt(this.At))
        : new LayoutMount(this.Tree, this.LaidIn, table);
}
