using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Something put down in a page's body, and where: a tree mounted as it is; a line of a block, a table's row, or a whole block, as laid — each mounted
/// for the reading the page is put together from only when it is asked for (<see cref="Mount"/>), so a page no reader reaches makes nothing for what
/// it holds.
/// </summary>
internal readonly record struct DocxPlaced
{
    private readonly LayoutMount? _mount;
    private readonly DocxRowLaid? _row;

    private readonly LayoutTree? _drawn;
    private readonly DocxFlowBlock? _block;

    /// <summary><paramref name="mount"/>, standing for what it names as it is, put down at <paramref name="at"/>.</summary>
    public DocxPlaced(LayoutMount mount, LayoutPoint at)
    {
        _mount = mount;
        this.At = at;
    }

    /// <summary><paramref name="line"/>, a tree <paramref name="block"/>'s tree puts down, put down at <paramref name="at"/>.</summary>
    public DocxPlaced(LayoutMount line, DocxFlowBlock block, LayoutPoint at)
    {
        _mount = line;
        _block = block;
        this.At = at;
    }

    /// <summary><paramref name="row"/> of <paramref name="table"/>, drawn as <paramref name="drawn"/>, put down at <paramref name="at"/>.</summary>
    public DocxPlaced(DocxRowLaid row, LayoutTree drawn, DocxFlowBlock table, LayoutPoint at)
    {
        _row = row;
        _drawn = drawn;
        _block = table;
        this.At = at;
    }

    /// <summary><paramref name="block"/>'s whole tree put down at <paramref name="at"/>.</summary>
    public DocxPlaced(DocxFlowBlock block, LayoutPoint at)
    {
        _block = block;
        this.At = at;
    }

    /// <summary>Where it is put down on the page.</summary>
    public LayoutPoint At { get; init; }

    /// <summary>The table's row it puts down, where it puts one down.</summary>
    internal DocxRowLaid? Row => _row;

    /// <summary>The block it puts down, or a line or a row of — null for a tree standing for what it names as it is.</summary>
    internal DocxFlowBlock? Block => _block;

    /// <summary>The mount it was put down with as laid — a line of a block's tree, or a tree standing for what it names as it is — or null.</summary>
    internal LayoutMount? Laid => _mount;

    /// <summary>How tall it is.</summary>
    public double Height => _row?.Height ?? this.Tree.Piece(0).Box.Height;

    /// <summary>The tree put down, as it was laid — its parts those of the reading it was laid from.</summary>
    public LayoutTree Tree => _drawn ?? _mount?.Tree ?? _block!.Tree!;

    /// <summary>The tree mounted for the reading the page is put together from, finding each part it names as that reading has it.</summary>
    public LayoutMount Mount() =>
        _row is not null ? _row.MountIn(_block!.Part, _drawn!)
        : _mount is null ? _block!.Mounted()
        : _block is null ? _mount
        : _block.Restated(_mount);
    }
