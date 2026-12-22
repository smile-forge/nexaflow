using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// One page as the paging fills it: its section, its number as it is counted and written, its paper in device-independent pixels, and what
/// stands on it — each tree put down where it stands, and what is drawn round them.
/// </summary>
internal sealed class DocxPage(DocxSection section, int sectionIndex, int number, bool firstOfSection)
{
    public DocxSection Section { get; } = section;

    public int SectionIndex { get; } = sectionIndex;

    /// <summary>Its number as counted — from where its section starts counting again.</summary>
    public int Number { get; } = number;

    public bool FirstOfSection { get; } = firstOfSection;

    public double Width => DocxUnits.Dip(Section.Width);

    public double Height => DocxUnits.Dip(Section.Height);

    /// <summary>How much room it takes among the pages: whole pixels, so every page starts on one and its lines are drawn where they were laid.</summary>
    public double Stacked => Math.Ceiling(Height);

    /// <summary>What its body holds: each tree or table's row, and where it is put down on the page.</summary>
    public List<DocxPlaced> Body { get; } = [];

    /// <summary>
    /// The footnotes its body's text refers to, under their separator — the note's id, none for the separator — each laid at its column's width,
    /// one under another from <see cref="Bottom"/>.
    /// </summary>
    public List<(string? Id, LayoutTree Tree, double Height, double X, double Width)> Notes { get; } = [];

    /// <summary>What poured it — a page kept from a pouring before is put down from the reading it was poured for, and its notes found again.</summary>
    public object? Poured { get; set; }

    /// <summary>The ids of the footnotes on it, so a note referred to twice on a page is set once.</summary>
    public HashSet<string> Noted { get; } = new(StringComparer.Ordinal);

    /// <summary>The drawings floating among its body's text, each where its anchor landed on it.</summary>
    public List<DocxAnchorAt> Anchors { get; } = [];

    /// <summary>
    /// What the drawings and frames floating on it keep its body's text off — its header's and footer's among them — each with what keeps it off: the
    /// drawing, or the frame's first paragraph — so each keeps text off once however often it is come to.
    /// </summary>
    public List<(object Source, DocxKeepOff KeepOff)> KeepOffs { get; } = [];

    /// <summary>What <see cref="KeepOffs"/> keeps text off, without the drawings.</summary>
    public IReadOnlyList<DocxKeepOff> KeptOff => _keptOff ??= new KeptOffView(this.KeepOffs);

    private KeptOffView? _keptOff;

    /// <summary>The keep-offs of a page read without the drawings keeping them, as the list changes.</summary>
    private sealed class KeptOffView(List<(object Source, DocxKeepOff KeepOff)> keepOffs) : IReadOnlyList<DocxKeepOff>
    {
        public DocxKeepOff this[int index] => keepOffs[index].KeepOff;

        public int Count => keepOffs.Count;

        public IEnumerator<DocxKeepOff> GetEnumerator()
        {
            foreach (var (_, keepOff) in keepOffs) yield return keepOff;
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => this.GetEnumerator();
    }

    /// <summary>
    /// Keeps this page's body's text off the drawing <paramref name="anchor"/> floats, where it stands (<see cref="Placed"/>) — once, however often its
    /// anchor is come to. False where it keeps nothing off, or already does.
    /// </summary>
    public bool KeepOff(DocxAnchorAt anchor)
    {
        foreach (var (source, _) in this.KeepOffs)
            if (ReferenceEquals(source, anchor.Drawing)) return false;

        if (DocxKeepOff.Of(anchor.Drawing.Placement, this.Placed(anchor)) is not { } keepOff) return false;

        this.KeepOffs.Add((anchor.Drawing, keepOff));
        return true;
    }

    /// <summary>
    /// Where the drawing <paramref name="anchor"/> floats stands on this page: where its anchor places it — or, where it may not overlap another
    /// (<c>allowOverlap="0"</c>) and keeps text off, moved down past each floating thing keeping text off that the page placed before it and that it
    /// would cross, as Word moves it. The same whenever it is asked, keeping text off or drawn.
    /// </summary>
    public LayoutRect Placed(DocxAnchorAt anchor)
    {
        var box = DocxFloating.Box(this, anchor);
        var placement = anchor.Drawing.Placement;
        // One laid out in its table cell stands in the cell, whatever floats beside the table.
        if (placement.AllowOverlap || (placement.LayoutInCell && anchor.Cell is not null) || DocxKeepOff.Of(placement, box) is null) return box;

        var before = this.KeepOffs.FindIndex(kept => ReferenceEquals(kept.Source, anchor.Drawing));
        if (before < 0) before = this.KeepOffs.Count;

        for (var moved = true; moved;)
        {
            moved = false;
            for (var at = 0; at < before; at++)
            {
                var other = this.KeepOffs[at].KeepOff;
                if (other.Box.X >= box.Right - Hair || box.X >= other.Box.Right - Hair || other.Box.Y >= box.Bottom - Hair || box.Y >= other.Box.Bottom - Hair
                    || other.Bottom <= box.Y) continue;

                box = new LayoutRect(box.X, other.Bottom, box.Width, box.Height);
                moved = true;
            }
        }

        return box;
    }

    /// <summary>
    /// Stops keeping this page's text off what <paramref name="sources"/> name — the drawings and frames of a paragraph moved on to the next page.
    /// </summary>
    public void Retract(ICollection<object> sources) => this.KeepOffs.RemoveAll(kept => sources.Contains(kept.Source));

    /// <summary>How near two edges come and still not cross: what floating rounding leaves where one stands on the other.</summary>
    private const double Hair = 0.01;

    /// <summary>The numbers its section gives its lines: each the number, and where its baseline ends, against the right of where it is set.</summary>
    public List<(string Number, LayoutPoint At)> Numbered { get; } = [];

    /// <summary>What is drawn on it round what its body holds — a paragraph's border, its shading — in the order drawn, behind the body.</summary>
    public List<Action<LayoutBuilder>> Behind { get; } = [];

    /// <summary>Where its body starts and ends down the page, once its header and footer are set.</summary>
    public double Top { get; set; }

    public double Bottom { get; set; }

    /// <summary>The trees its header and footer came to, where it has them, and where each is put down.</summary>
    public (LayoutTree Tree, LayoutPoint At)? Header { get; set; }

    public (LayoutTree Tree, LayoutPoint At)? Footer { get; set; }
}
