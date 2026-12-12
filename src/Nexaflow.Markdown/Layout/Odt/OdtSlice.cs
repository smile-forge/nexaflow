using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>
/// One piece of a document's flow laid once — a line of a paragraph, a row of a table, a block set in columns — as a tree of its own, and
/// what the pages need to know to place it: how tall it is, the room above and below it, whether it may be parted from what follows, what
/// breaks before it, and the footnotes and frames that go where it goes.
///
/// <para>
/// <strong>Kept from one laying to the next.</strong> What a block of the text was laid as is kept with the block (<see cref="OdtBuilder"/>),
/// and handed to the pages again as copies saying where the block now stands (<see cref="MovedTo"/>): each tree is laid at most once, put
/// down as it was laid and asked through a mount that finds every part it names where that part now stands (<see cref="PutDown"/>).
/// </para>
/// </summary>
internal sealed class OdtSlice
{
    private Func<LayoutTree>? _lay;

    /// <summary>The slice this one was copied from (<see cref="MovedTo"/>, <see cref="Again"/>), which lays its tree once for every copy — or null for one laid as itself.</summary>
    private readonly OdtSlice? _laidAs;

    /// <summary>Its tree held under a top standing for nothing, made the first time it is put down.</summary>
    private LayoutTree? _mountable;
    private LayoutTree? _tree;

    /// <summary>A slice laid already.</summary>
    public OdtSlice(LayoutTree tree, double height)
    {
        _tree = tree;
        Height = height;
    }

    /// <summary>A slice whose tree is laid only once the page it lands on is laid: its height said from what was measured of it.</summary>
    public OdtSlice(Func<LayoutTree> lay, double height)
    {
        _lay = lay;
        Height = height;
    }

    /// <summary>A copy of <paramref name="laidAs"/>, putting down the tree it lays.</summary>
    private OdtSlice(OdtSlice laidAs)
    {
        _laidAs = laidAs._laidAs ?? laidAs;
        Height = laidAs.Height;
    }

    /// <summary>
    /// Its tree, laid the first time something asks for it — whatever laid it let go of then, so a slice kept from one laying to the next holds
    /// nothing of the laying that made it once its tree is made. A copy's is the tree of the slice it was copied from. A slice put down on a page
    /// holds its tree only as it is put down (<see cref="Mountable"/>), and is never asked for it again.
    /// </summary>
    public LayoutTree Tree
    {
        get
        {
            if (_laidAs is not null) return _laidAs.Tree;

            if (_tree is null)
            {
                if (_lay is null) throw new InvalidOperationException("A slice put down on a page holds its tree only as it is put down.");

                _tree = _lay();
                _lay = null;
            }

            return _tree;
        }
    }

    /// <summary>
    /// Its tree as a mount puts it down (<see cref="OdtMove.Mountable"/>) — made once for the slice and every copy of it, the tree it holds handed
    /// over to it, so the slice keeps its tree once.
    /// </summary>
    private LayoutTree Mountable
    {
        get
        {
            if (_laidAs is not null) return _laidAs.Mountable;
            if (_mountable is not null) return _mountable;

            _mountable = OdtMove.Mountable(Tree);
            _tree = null;
            return _mountable;
        }
    }

    public double Height { get; }

    /// <summary>
    /// Where what it was laid from now stands, where it was laid for an earlier reading and kept — or null for one laid for this reading: its
    /// tree is put down restated for it, and the source it stands for is moved along with it.
    /// </summary>
    public OdtMove? Move { get; private init; }

    /// <summary>The stretch of source it is drawn from — what a page laid of it says it laid — or null for a slice drawn from none.</summary>
    public (int Start, int End)? Source { get; set; }

    /// <summary>How far in from the left of the room it is laid in it stands.</summary>
    public double X { get; set; }

    /// <summary>The room above it, left out at the top of a page or a column.</summary>
    public double Before { get; set; }

    /// <summary>The room below it.</summary>
    public double After { get; set; }

    /// <summary>Whether it must stand on the same page or column as the slice after it.</summary>
    public bool KeepWithNext { get; set; }

    public OdtBreak BreakBefore { get; set; }

    public OdtBreak BreakAfter { get; set; }

    /// <summary>The master page the page it starts is set on, where it starts one on a master page of its own.</summary>
    public string? Master { get; set; }

    /// <summary>The number the page it starts is numbered from, where it says.</summary>
    public int? PageNumber { get; set; }

    /// <summary>The footnotes its lines cite, laid at the width of a page's footnotes, each a slice of its own.</summary>
    public List<OdtSlice>? Notes { get; set; }

    /// <summary>The frames anchored to the page it lands on, placed on that page.</summary>
    public List<OdtFloat>? Floats { get; set; }

    /// <summary>A block set in columns of its own, where it is one: its slices, each laid at a column's width.</summary>
    public OdtColumnBlock? Columns { get; set; }

    /// <summary>The rows a table repeats at the top of each page it runs onto, where it is one of that table's rows.</summary>
    public List<OdtSlice>? Repeats { get; set; }

    /// <summary>Whether it is one of the rows a table repeats — never repeated before itself.</summary>
    public bool Repeated { get; set; }

    /// <summary>
    /// How it is parted where it does not fit what is left of its page or column — given the room left, as much of it as fits there and the rest
    /// to go on after — or null where it is never parted: a table's row that may break across pages, as LibreOffice lets one by default. The
    /// parting answers null where nothing of it fits the room, or all of it does.
    /// </summary>
    public Func<double, (OdtSlice Head, OdtSlice Tail)?>? Parting { get; set; }

    /// <summary>The same tree placed again: a table's heading row repeated on another page.</summary>
    public OdtSlice Again() => new(this) { X = X, Source = Source, Move = Move };

    /// <summary>
    /// A copy for the pages to place, standing where <paramref name="move"/> says what it was laid from now stands — or where it was laid, where
    /// there is none — and everything it carries with it copied so too: its notes, its frames, its columns, the rows it repeats, what parting it
    /// comes to. The tree is laid once, by whichever asks first.
    /// </summary>
    public OdtSlice MovedTo(OdtMove? move) => new(this)
    {
        Move = move,
        Source = Source is { } source && move is { } moved ? (source.Start + moved.By, source.End + moved.By) : Source,
        X = X,
        Before = Before,
        After = After,
        KeepWithNext = KeepWithNext,
        BreakBefore = BreakBefore,
        BreakAfter = BreakAfter,
        Master = Master,
        PageNumber = PageNumber,
        Repeated = Repeated,
        Notes = Notes?.ConvertAll(note => note.MovedTo(move)),
        Floats = move is null ? Floats?.ToList() : Floats?.ConvertAll(drift => drift with { Move = move }),
        Columns = Columns is { } columns ? columns with { Slices = columns.Slices.ConvertAll(slice => slice.MovedTo(move)) } : null,
        Repeats = Repeats?.ConvertAll(row => row.MovedTo(move)),
        Parting = Parting is { } parting ? room => parting(room) is { } parts ? (parts.Head.MovedTo(move), parts.Tail.MovedTo(move)) : null : null,
    };

    /// <summary>Puts its tree down in <paramref name="into"/> at <paramref name="at"/>, as one piece: restated for where what it was laid from now stands, where it moved.</summary>
    public void PutDown(LayoutBuilder into, LayoutPoint at) => into.Mount(Move is { } move ? new LayoutMount(Mountable, move.From, move.Now) : new LayoutMount(Mountable), at);
}
