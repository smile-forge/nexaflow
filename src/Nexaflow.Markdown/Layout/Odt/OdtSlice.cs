using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>
/// One piece of a document's flow laid once — a line of a paragraph, a row of a table, a block set in columns — as a tree of its own, and
/// what the pages need to know to place it: how tall it is, the room above and below it, whether it may be parted from what follows, what
/// breaks before it, and the footnotes and frames that go where it goes.
/// </summary>
internal sealed class OdtSlice
{
    private readonly Func<LayoutTree> _lay;
    private LayoutTree? _tree;

    /// <summary>A slice laid already.</summary>
    public OdtSlice(LayoutTree tree, double height)
    {
        _tree = tree;
        _lay = () => tree;
        Height = height;
    }

    /// <summary>A slice whose tree is laid only once the page it lands on is laid: its height said from what was measured of it.</summary>
    public OdtSlice(Func<LayoutTree> lay, double height)
    {
        _lay = lay;
        Height = height;
    }

    /// <summary>Its tree, laid the first time something asks for it.</summary>
    public LayoutTree Tree => _tree ??= _lay();

    public double Height { get; }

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
    public OdtSlice Again() => new(() => Tree, Height) { X = X, Source = Source };
}
