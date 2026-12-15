using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Layout.Prose;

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
/// <para>
/// <strong>Laid when it is poured.</strong> A block nothing laid before is laid only once the pouring comes to it (<see cref="LaidBy"/>), by the
/// laying of the build that pours it: pages poured only as far as the reader reaches lay only the blocks on them, however long the body is.
/// </para>
/// </summary>
internal sealed class DocxFlowBlock
{
    private readonly DocxBlockAt _where;

    /// <summary>What lays the block once it is poured — null once it is laid.</summary>
    private DocxFlowLaying? _laying;

    private ContentPart? _laidFrom;
    private LayoutTree? _tree;
    private double _height;
    private DocxTableLaid? _table;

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
        _laidFrom = laidFrom;
        _tree = tree;
        _height = height;
    }

    /// <summary>The block <paramref name="node"/>, standing where <paramref name="where"/> says, to be laid as <paramref name="laying"/> says once it is poured.</summary>
    public DocxFlowBlock(DocxBlockAt where, ContentNode node, DocxFlowLaying laying)
    {
        _where = where;
        this.Node = node;
        _laying = laying;
    }

    /// <summary>What the block is.</summary>
    public ContentNode Node { get; }

    /// <summary>The block as the reading being laid reads it — made the first time it is asked for.</summary>
    public ContentPart Part => _where.Part;

    /// <summary>Where the block begins in the reading being laid — found without making its part.</summary>
    public int Start => _where.Start;

    /// <summary>Where the block stands in the reading being laid — kept by the block from one laying to the next.</summary>
    internal DocxBlockAt Where => _where;

    /// <summary>Whether the block is laid — false for one the pouring has not come to yet.</summary>
    public bool IsLaid => _laying is null;

    /// <summary>Whether, laid, it lays as nothing: no tree and no rows, so nothing of it is poured.</summary>
    public bool LaysNothing => this.IsLaid && _tree is null && _table is null;

    /// <summary>The block as the reading its tree was laid from had it.</summary>
    public ContentPart LaidFrom => this.IsLaid ? _laidFrom! : throw Unlaid();

    /// <summary>Its tree as laid — none for a table, laid as its rows.</summary>
    public LayoutTree? Tree => this.IsLaid ? _tree : throw Unlaid();

    public double Height => this.IsLaid ? _height : throw Unlaid();

    /// <summary>The table it is, laid as its rows — null for any other block.</summary>
    public DocxTableLaid? Table
    {
        get => this.IsLaid ? _table : throw Unlaid();
        init => _table = value;
    }

    /// <summary>
    /// The block, laid by <paramref name="blocks"/> where it is not yet: a table as its rows — followed from the table it stood for, where only its rows
    /// changed — and any other block as its tree, which the block's place among the blocks keeps for the laying after.
    /// </summary>
    public DocxFlowBlock LaidBy(DocxBlockLaying blocks)
    {
        if (_laying is not { } laying) return this;

        var part = this.Part;
        if (this.Node is DocxTable table)
        {
            var rows = blocks.TableKept(table, laying.Width, null) ?? blocks.TableLaid(part, table, laying.Story, laying.Width, null, laying.Was, laying.Within);
            (_laidFrom, _tree, _height, _table) = (part, null, rows.Height, rows);
        }
        else if (blocks.Lay(part, laying.Story, laying.Width) is { } laid)
        {
            if (laying.Keeping is { } keeping) keeping.Last = new KeptLaying(part, laid.Tree, laid.Height, laying.Width, [], laying.Width, laying.IsReadOnly);
            (_laidFrom, _tree, _height) = (part, laid.Tree, laid.Height);
        }
        else
        {
            _laidFrom = part;
        }

        _laying = null;
        return this;
    }

    /// <summary><paramref name="mount"/>, one of the trees its tree puts down, put down for the block as it now reads.</summary>
    public LayoutMount Restated(LayoutMount mount) => ReferenceEquals(this.LaidFrom, this.Part) ? mount : new LayoutMount(mount, this.LaidFrom, this.Part);

    /// <summary>Its whole tree, mounted for the block as it now reads.</summary>
    public LayoutMount Mounted() => ReferenceEquals(this.LaidFrom, this.Part) ? new LayoutMount(this.Tree!) : new LayoutMount(this.Tree!, this.LaidFrom, this.Part);

    private static InvalidOperationException Unlaid() => new("A block is laid before what it was laid as is asked after: the pouring lays it as it comes to it.");
}

/// <summary>
/// How a block not laid yet is laid once it is poured: in the story <paramref name="Story"/>, at <paramref name="Width"/>; a table followed from
/// <paramref name="Was"/>, the table it stood for, where only the rows <paramref name="Within"/> names changed; any other block kept, once laid, in
/// <paramref name="Keeping"/>, its place among the blocks, for the laying after.
/// </summary>
internal sealed record DocxFlowLaying(string Story, double Width, bool IsReadOnly, LaidBlock? Keeping, ContentNode? Was, IReadOnlyList<Pipeline.ChildChange>? Within);
