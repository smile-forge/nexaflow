using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// A block of a section laid at its column's width: the paragraph or table it is, and its tree (<see cref="DocxBlockLaying"/>) — or, for a table,
/// its rows as laid (<see cref="Table"/>), which the paging puts down one by one and nothing draws as one tree.
///
/// <para>
/// <strong>A block kept is put down as it was laid.</strong> Its tree names the parts of the reading it was laid from (<see cref="LaidFrom"/>);
/// where the block stands in the reading now is made only when something asks (<see cref="Part"/>) — a page a reader reaches, put together — so
/// a keystroke makes nothing for the blocks of a long body it did not reach.
/// </para>
/// </summary>
internal sealed class DocxFlowBlock
{
    private readonly DocxBlockAt _where;

    /// <summary>A block laid now from <paramref name="part"/>.</summary>
    public DocxFlowBlock(ContentPart part, LayoutTree? tree, double height) : this(new DocxBlockAt().Is(part), part.Node, part, tree, height)
    {
    }

    /// <summary>
    /// The block <paramref name="node"/>, standing where <paramref name="where"/> says in the reading being laid, laid as <paramref name="tree"/> from
    /// <paramref name="laidFrom"/> — the very block, or the same as a reading before read it.
    /// </summary>
    public DocxFlowBlock(DocxBlockAt where, ContentNode node, ContentPart laidFrom, LayoutTree? tree, double height)
    {
        _where = where;
        this.Node = node;
        this.LaidFrom = laidFrom;
        this.Tree = tree;
        this.Height = height;
    }

    /// <summary>What the block is.</summary>
    public ContentNode Node { get; }

    /// <summary>The block as the reading being laid reads it — made the first time it is asked for.</summary>
    public ContentPart Part => _where.Part;

    /// <summary>Where the block begins in the reading being laid — found without making its part.</summary>
    public int Start => _where.Start;

    /// <summary>Where the block stands in the reading being laid — kept by the block from one laying to the next.</summary>
    internal DocxBlockAt Where => _where;

    /// <summary>The block as the reading its tree was laid from had it.</summary>
    public ContentPart LaidFrom { get; }

    /// <summary>Its tree as laid — none for a table, laid as its rows.</summary>
    public LayoutTree? Tree { get; }

    public double Height { get; }

    /// <summary>The table it is, laid as its rows — null for any other block.</summary>
    public DocxTableLaid? Table { get; init; }

    /// <summary><paramref name="mount"/>, one of the trees its tree puts down, put down for the block as it now reads.</summary>
    public LayoutMount Restated(LayoutMount mount) => ReferenceEquals(this.LaidFrom, this.Part) ? mount : new LayoutMount(mount, this.LaidFrom, this.Part);

    /// <summary>Its whole tree, mounted for the block as it now reads.</summary>
    public LayoutMount Mounted() => ReferenceEquals(this.LaidFrom, this.Part) ? new LayoutMount(this.Tree!) : new LayoutMount(this.Tree!, this.LaidFrom, this.Part);
}
