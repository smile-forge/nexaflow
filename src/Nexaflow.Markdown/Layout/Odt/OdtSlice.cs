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

    /// <summary>What lays its tree into the piece a mount puts down for it (<see cref="Mountable"/>), and the medium that piece is laid in.</summary>
    private Action<LayoutBuilder>? _layInto;
    private ILayoutMedium? _medium;

    /// <summary>The same slice of its block laid again from the block as it now reads, where it let go of what would lay it (<see cref="LaidAgainBy"/>).</summary>
    private Func<OdtSlice>? _again;

    /// <summary>The slice this one was copied from (<see cref="MovedTo"/>, <see cref="Again"/>), which lays its tree once for every copy — or null for one laid as itself.</summary>
    private readonly OdtSlice? _laidAs;

    /// <summary>Its tree held under a top standing for nothing, made the first time it is put down.</summary>
    private LayoutTree? _mountable;
    private LayoutTree? _tree;

    /// <summary>
    /// The block its tree is laid as part of, as that block read when the tree was laid — what a mount finds the tree's parts again from — or null
    /// for a slice of a block nothing keeps from one laying to the next.
    /// </summary>
    private ContentPart? _laidFrom;

    /// <summary>Whether it holds no tree and nothing to lay one with: a slice kept from a laying that let go of what would have laid it.</summary>
    private bool Unlaid => _tree is null && _mountable is null && _lay is null && _layInto is null && _again is null;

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

    /// <summary>
    /// A slice whose tree is laid only once the page it lands on is laid, by <paramref name="lay"/> straight into the piece a mount puts down for it
    /// (<see cref="Mountable"/>) in <paramref name="medium"/> — laid once, never copied under it: its height said from what was measured of it.
    /// </summary>
    public OdtSlice(Action<LayoutBuilder> lay, ILayoutMedium medium, double height)
    {
        (_layInto, _medium) = (lay, medium);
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
                _tree = _lay is { } lay ? lay()
                    : _layInto is { } layInto ? LaidAlone(layInto, _medium!)
                    : _again is { } again ? again().Tree
                    : throw new InvalidOperationException("A slice put down on a page holds its tree only as it is put down.");

                (_lay, _layInto, _medium, _again) = (null, null, null, null);
            }

            return _tree;
        }
    }

    /// <summary>
    /// Its tree as a mount puts it down — under a top standing for nothing, made once for the slice and every copy of it. A slice that lays straight
    /// into that top, asked for no tree before, lays it so; one laid again is the tree the same slice laid again makes; any other has the tree it holds
    /// handed over to one (<see cref="OdtMove.Mountable"/>). Whatever laid it is let go of then, so the slice keeps its tree once.
    /// </summary>
    private LayoutTree Mountable
    {
        get
        {
            if (_laidAs is not null) return _laidAs.Mountable;
            if (_mountable is not null) return _mountable;

            _mountable = _tree is null && _layInto is { } lay ? LaidInto(lay, _medium!)
                : _tree is null && _again is { } again ? again().Mountable
                : OdtMove.Mountable(Tree);

            (_tree, _lay, _layInto, _medium, _again) = (null, null, null, null, null);
            return _mountable;
        }
    }

    /// <summary>The tree <paramref name="lay"/> lays, alone: its top the piece it lays.</summary>
    private static LayoutTree LaidAlone(Action<LayoutBuilder> lay, ILayoutMedium medium)
    {
        var into = new LayoutBuilder(medium);
        lay(into);

        return into.Seal();
    }

    /// <summary>The tree <paramref name="lay"/> lays, under a top standing for nothing.</summary>
    private static LayoutTree LaidInto(Action<LayoutBuilder> lay, ILayoutMedium medium)
    {
        var into = new LayoutBuilder(medium);
        into.Open(OdtPieceKinds.Slice, stops: LayoutStops.None);
        lay(into);
        into.Close();

        return into.Seal();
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
    /// Which of the text's blocks the pages placed it for, by where that block comes among them (<see cref="OdtPage.FilledFrom"/>) — what a page
    /// taken as it was for a later reading finds the block it stands for there by; -1 until it is handed to the pages.
    /// </summary>
    public int PlacedFor { get; set; } = -1;

    /// <summary>Whether it is a slice of a block kept from one laying to the next, so a later reading can put it down again as it was laid.</summary>
    public bool OfKeptBlock => (_laidAs ?? this)._laidFrom is not null;

    /// <summary>The slice every copy of this one is a copy of — itself, for one laid as itself.</summary>
    public OdtSlice Original => _laidAs ?? this;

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

    /// <summary>
    /// Puts its tree down in <paramref name="into"/> at <paramref name="at"/>, as one piece: restated, where it was laid from an earlier reading of its
    /// block, for where that block now stands.
    /// </summary>
    public void PutDown(LayoutBuilder into, LayoutPoint at)
    {
        // Laid first: a slice laid again says it was laid from the block as it reads now.
        var mountable = Mountable;
        var original = _laidAs ?? this;
        var (from, move) = (original._laidFrom, Move);

        if (from is null || move is null || ReferenceEquals(from, move.Now))
        {
            into.Mount(original._standing ??= new LayoutMount(mountable), at);
            return;
        }

        // Every slice of a block moved the one way finds its parts again through the one move.
        into.Mount(new LayoutMount(mountable, ReferenceEquals(from, move.From) ? move.Parts : new MovedParts(from, move.Now)), at);
    }

    /// <summary>
    /// Puts its tree down in <paramref name="into"/> at <paramref name="at"/> for a later reading than the one its page was filled from: each part
    /// it names found in <paramref name="now"/>, the block it stands for as that reading has it — from the block its tree was laid from, or, for a
    /// tree laid for the reading its page was filled from, <paramref name="filledFor"/>, the block as that reading had it — the way
    /// <paramref name="moved"/> finds them from one to the other, which the page finds once for every slice it puts down from the same block.
    /// </summary>
    public void PutDown(LayoutBuilder into, LayoutPoint at, ContentPart filledFor, ContentPart now, Func<ContentPart, ContentPart, MovedParts> moved)
    {
        // Laid first: a slice laid again says it was laid from the block as it reads now.
        var mountable = Mountable;
        var original = _laidAs ?? this;
        var from = original._laidFrom ?? filledFor;

        into.Mount(ReferenceEquals(from, now) ? original._standing ??= new LayoutMount(mountable) : new LayoutMount(mountable, moved(from, now)), at);
    }

    /// <summary>Its tree put down where it was laid, made the first time it is: the same mount every time it is put down so.</summary>
    private LayoutMount? _standing;

    /// <summary>Says it, and everything it carries, is laid from <paramref name="block"/>: a slice of a block kept from one laying to the next.</summary>
    public void Kept(ContentPart block)
    {
        _laidFrom = block;
        Each(slice => slice.Kept(block));
    }

    /// <summary>
    /// Lets go of what would lay its tree, and of everything that holds — the runs measured, the parts they name — where its tree was not laid: a slice
    /// kept from one laying to the next holds its heights, and its tree once laid, and nothing more.
    /// </summary>
    public void LetGo()
    {
        if (_laidAs is not null) return;
        if (_tree is null && _mountable is null) (_lay, _layInto, _medium, _again) = (null, null, null, null);

        Each(slice => slice.LetGo());
    }

    /// <summary>
    /// Whether laying it again could ever be asked of it (<see cref="LaidAgainBy"/>): a slice laid as itself that let go of what would lay it, or that
    /// carries slices of its own — its notes, its columns' slices, the rows it repeats.
    /// </summary>
    public bool Rearms => _laidAs is null && (Unlaid || Notes is { Count: > 0 } || Columns is { Slices.Count: > 0 } || Repeats is { Count: > 0 });

    /// <summary>
    /// Laid, where it let go of what would lay it, as <paramref name="again"/> lays the same slice of its block laid again from <paramref name="now"/> —
    /// the block as it reads now, which reads as it did — and so with everything it carries.
    /// </summary>
    public void LaidAgainBy(Func<OdtSlice> again, ContentPart now)
    {
        if (_laidAs is not null) return;

        if (Unlaid)
        {
            _again = again;
            _laidFrom = now;
        }

        for (var at = 0; at < (Notes?.Count ?? 0); at++)
        {
            var note = at;
            Notes![note].LaidAgainBy(() => again().Notes![note], now);
        }

        for (var at = 0; at < (Columns?.Slices.Count ?? 0); at++)
        {
            var column = at;
            Columns!.Slices[column].LaidAgainBy(() => again().Columns!.Slices[column], now);
        }

        for (var at = 0; at < (Repeats?.Count ?? 0); at++)
        {
            var row = at;
            Repeats![row].LaidAgainBy(() => again().Repeats![row], now);
        }
    }

    /// <summary>Does <paramref name="each"/> to every slice it carries: its notes, its columns' slices, the rows it repeats.</summary>
    private void Each(Action<OdtSlice> each)
    {
        Notes?.ForEach(each);
        Columns?.Slices.ForEach(each);
        Repeats?.ForEach(each);
    }
}
