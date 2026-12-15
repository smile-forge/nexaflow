using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>
/// One page: what it is set on, its number, what was placed in its body and where, and its footnotes and frames.
///
/// <para>
/// <strong>Filled from one reading, put down for any later one.</strong> Everything on it names the block of the text it was placed for, by
/// where that block came among the blocks of the reading the page was filled from (<see cref="FilledFrom"/>). A later reading whose filling
/// takes the page as it was holds it as a view of its own (<see cref="ForReading"/>): the same contents, its blocks, and how far along them and
/// along the source the blocks the page stands for now stand — so everything on it is put down for where it now stands, and nothing is copied.
/// A view holds only that: what the page is and holds stays with the page as it was filled (<see cref="Filled"/>), so a reading taking a long
/// document's pages as they were makes a few words for each.
/// </para>
/// </summary>
internal sealed class OdtPage
{
    /// <summary>What the page is and holds, made once as it is filled and shared by every reading's view of it.</summary>
    private readonly Facts _facts;

    public OdtPage(OdtMasterPage? master, OdtPageLook look, int number, bool first, IReadOnlyList<ContentPart> filledFrom)
    {
        _facts = new Facts(this, master, look, number, first, filledFrom);
        Blocks = filledFrom;
    }

    /// <summary><paramref name="filled"/> as a later reading holds it: its blocks <paramref name="along"/> further on in <paramref name="blocks"/>, its source <paramref name="by"/>.</summary>
    private OdtPage(OdtPage filled, IReadOnlyList<ContentPart> blocks, int along, int by)
    {
        _facts = filled._facts;
        (Blocks, Along, By) = (blocks, filled.Along + along, filled.By + by);
    }

    /// <summary>What a page is and holds, as it was filled.</summary>
    private sealed class Facts(OdtPage page, OdtMasterPage? master, OdtPageLook look, int number, bool first, IReadOnlyList<ContentPart> filledFrom)
    {
        public readonly OdtPage Page = page;
        public readonly OdtMasterPage? Master = master;
        public readonly OdtPageLook Look = look;
        public readonly int Number = number;
        public readonly bool First = first;
        public readonly IReadOnlyList<ContentPart> FilledFrom = filledFrom;
        public readonly List<(OdtSlice Slice, double X, double Y)> Placed = [];
        public readonly List<OdtSlice> Notes = [];
        public readonly List<OdtFloat> Floats = [];
        public double BodyTop;
        public double BodyBottom;
        public (int Block, int Slice)? Start;
        public bool WholeKept = true;
    }

    public OdtMasterPage? Master => _facts.Master;

    public OdtPageLook Look => _facts.Look;

    public int Number => _facts.Number;

    /// <summary>Whether it is the first page of its master page — which shows the master's first-page header and footer, where it has them.</summary>
    public bool First => _facts.First;

    /// <summary>Whether it is a left-hand page: an even one.</summary>
    public bool Left => Number % 2 == 0;

    public List<(OdtSlice Slice, double X, double Y)> Placed => _facts.Placed;

    public List<OdtSlice> Notes => _facts.Notes;

    public List<OdtFloat> Floats => _facts.Floats;

    /// <summary>Where its body starts and ends, down the page, and how tall its header and footer stand.</summary>
    public double BodyTop
    {
        get => _facts.BodyTop;
        set => _facts.BodyTop = value;
    }

    public double BodyBottom
    {
        get => _facts.BodyBottom;
        set => _facts.BodyBottom = value;
    }

    public double NotesHeight => Notes.Sum(note => note.Height);

    /// <summary>The text's blocks as the reading it was filled from had them: what everything on it names its block by (<see cref="OdtSlice.PlacedFor"/>).</summary>
    public IReadOnlyList<ContentPart> FilledFrom => _facts.FilledFrom;

    /// <summary>The text's blocks as the reading laying it has them — <see cref="FilledFrom"/> for a page this laying filled.</summary>
    public IReadOnlyList<ContentPart> Blocks { get; }

    /// <summary>How many places further on in <see cref="Blocks"/> the blocks it stands for now stand than in <see cref="FilledFrom"/>.</summary>
    public int Along { get; }

    /// <summary>How many characters further along the source what it stands for now stands than when it was filled.</summary>
    public int By { get; }

    /// <summary>
    /// The page as it was filled — itself, for a page this laying filled — which every later reading's view of it shares: the very page, set on the
    /// very paper, holding the very slices, wherever what they stand for has moved.
    /// </summary>
    public OdtPage Filled => _facts.Page;

    /// <summary>
    /// What it starts with, where that is a slice of one block with the rest of that block after it and nothing carried onto it from the page
    /// before — the block by where it comes in <see cref="FilledFrom"/>, and which of its slices — or null where it starts any other way.
    /// </summary>
    public (int Block, int Slice)? Start
    {
        get => _facts.Start;
        set => _facts.Start = value;
    }

    /// <summary><see cref="Start"/>, its block by where it comes in <see cref="Blocks"/>.</summary>
    public (int Block, int Slice)? StartNow => Start is { } start ? (start.Block + Along, start.Slice) : null;

    /// <summary>Whether everything on it is of a block kept from one laying to the next, so a later reading may take it as it was.</summary>
    public bool WholeKept
    {
        get => _facts.WholeKept;
        set => _facts.WholeKept = value;
    }

    /// <summary>It, as a reading whose blocks are <paramref name="blocks"/> holds it: its blocks <paramref name="along"/> further on in them, its source <paramref name="by"/>.</summary>
    public OdtPage ForReading(IReadOnlyList<ContentPart> blocks, int along, int by) => new(this, blocks, along, by);

    /// <summary>Whether this laying filled it, rather than taking it from an earlier filling.</summary>
    public bool FilledHere => Native;

    /// <summary>The blocks everything on it stands for, by where they come in <see cref="Blocks"/> — once or more each.</summary>
    public IEnumerable<int> BlocksOn()
    {
        foreach (var (slice, _, _) in Placed) yield return slice.PlacedFor + Along;
        foreach (var note in Notes) yield return note.PlacedFor + Along;
        foreach (var drift in Floats) yield return drift.PlacedFor + Along;
    }

    /// <summary>Whether it was filled by the reading laying it.</summary>
    private bool Native => ReferenceEquals(Blocks, FilledFrom);

    /// <summary>Puts <paramref name="slice"/>, which is on it, down in <paramref name="into"/> at <paramref name="at"/>, for where what it stands for now stands.</summary>
    public void PutDown(OdtSlice slice, LayoutBuilder into, LayoutPoint at)
    {
        if (Native) slice.PutDown(into, at);
        else slice.PutDown(into, at, FilledFrom[slice.PlacedFor], Blocks[slice.PlacedFor + Along], _found ??= Found);
    }

    /// <summary>
    /// Where each part laid from <paramref name="from"/> stands in <paramref name="now"/>, the same block as this reading has it — found once for every
    /// slice put down from the block, so the lines of a paragraph find their parts again the one way.
    /// </summary>
    private MovedParts Found(ContentPart from, ContentPart now)
    {
        _moved ??= new Dictionary<ContentPart, MovedParts>(ReferenceEqualityComparer.Instance);
        if (!_moved.TryGetValue(from, out var moved)) _moved[from] = moved = new MovedParts(from, now);

        return moved;
    }

    private Dictionary<ContentPart, MovedParts>? _moved;
    private Func<ContentPart, ContentPart, MovedParts>? _found;

    /// <summary>Puts <paramref name="drift"/>, which is on it, down in <paramref name="into"/>, for where what it stands for now stands.</summary>
    public void PutDown(OdtFloat drift, LayoutBuilder into)
    {
        if (Native) drift.PutDown(into);
        else drift.PutDown(into, FilledFrom[drift.PlacedFor], Blocks[drift.PlacedFor + Along]);
    }

    /// <summary>The stretch of source <paramref name="slice"/>, which is on it, is drawn from, where it now stands.</summary>
    public (int Start, int End)? SourceOf(OdtSlice slice) =>
        slice.Source is { } source && By != 0 ? (source.Start + By, source.End + By) : slice.Source;
}
