using Avalonia.Controls;
using Avalonia.Threading;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// Finding a place in the document — a search, a line, a heading, a reference somebody saved — asked of the engine, which finds it and goes
/// there (<see cref="ContentFinder.Word"/>, <see cref="ContentPlaces.Go"/>). What is left here is the page's: how much of the content it shows,
/// and, for content shown whole, bringing a place onto the screen of whatever holds it. What a search means is the page's own: it hands the
/// occurrences its query matches to <see cref="Find(Func{string, IReadOnlyList{ValueTuple{int, int}}}, int)"/> and reads back what was found.
/// </summary>
public sealed partial class NexaTextSurface
{
    /// <summary>Everywhere the document says what was looked for, in the order a reader comes to them.</summary>
    public IReadOnlyList<(int Start, int Length)> Found => _engine.Find.Found;

    /// <summary>Which of them is being looked at, or -1 for none.</summary>
    public int At => _engine.Find.At;

    /// <summary>
    /// Looks for <paramref name="term"/> and goes to the first place it is — both where it is written and where it is only drawn, which is what a
    /// reader means by what the page says.
    /// </summary>
    public int Find(string? term) => _engine.Find.Word(term);

    /// <summary>
    /// The same, for a question more complicated than a word — what a search box worked out — going to the first place at or after
    /// <paramref name="from"/> in the source, and round to the first where none is (<see cref="ContentFinder.In"/>).
    /// </summary>
    public int Find(Func<string, IReadOnlyList<(int Index, int Length)>>? occurrences, int from = 0) => _engine.Find.In(occurrences, from);

    /// <summary>
    /// Narrows what is shown to the places named by their order in <see cref="Found"/>, and says how many are left — for a host whose own list
    /// of results has been filtered since.
    /// </summary>
    public int Restrict(IReadOnlySet<int> keep) => _engine.Find.Restrict(keep);

    /// <summary>
    /// Shows <paramref name="places"/>, which a host found itself, with the one at <paramref name="at"/> the one being looked at — moving
    /// nothing, since the host says when to go to one (<see cref="PickOut"/>). They are carried through each edit, not found again: the host
    /// found them.
    /// </summary>
    public void ShowFound(IReadOnlyList<(int Start, int Length)> places, int at) => _engine.Find.Show(places, at);

    /// <summary>Picks out <paramref name="place"/> and brings it onto the page, as going to a place found does.</summary>
    public bool PickOut((int Start, int Length) place) => _engine.Places.Go(place);

    /// <summary>What a place reads as, for a host listing what it found — the line it is on, tidied.</summary>
    public string Preview(int at) => _engine.Find.Preview(at);

    /// <summary>How far down the document each place found is, from nought at the top to one at the bottom — for a strip beside the scrollbar marking where they are.</summary>
    public IReadOnlyList<double> SearchMarkPositions() => _engine.Find.MarkPositions();

    /// <summary>The next place, coming back round to the first.</summary>
    public bool Next() => _engine.Find.Next();

    /// <summary>The one before, coming back round to the last.</summary>
    public bool Previous() => _engine.Find.Previous();

    /// <summary>Steps <paramref name="by"/> places on — back where it is less than nought — coming round at either end.</summary>
    public void Step(int by) => _engine.Find.Step(by);

    /// <summary>Stops looking, which is a repaint and nothing else.</summary>
    public void Stop() => _engine.Find.Stop();

    // ── Going to a place ────────────────────────────────────────────────────

    /// <summary>Goes to a line, counting from one — and to the whole of whatever drew it, where a line is inside a picture.</summary>
    public bool GoTo(int line) => _engine.Places.Line(line);

    /// <summary>
    /// Goes where a deep link leads (<see cref="ContentPath"/>) — a heading by the name it answers to, and what the link says under it in its
    /// section — or as far as it still does, and says whether the document had any of it.
    /// </summary>
    public bool GoTo(ContentPath path) => _engine.Places.Path(path);

    /// <summary>Every heading of the document's own laid, in the order written — what an outline of it lists (<see cref="OutlineChanged"/>).</summary>
    public IReadOnlyList<OutlineHeading> Headings => _engine.Places.Headings;

    /// <summary>Goes to a heading a list of them handed on, wherever it now stands; false where no heading answers to it any more.</summary>
    public bool Show(OutlineHeading heading) => _engine.Places.Heading(heading);

    /// <summary>Where a heading a list of them handed on now starts in the source, or null where no heading answers to it any more.</summary>
    public int? StartOf(OutlineHeading heading) => _engine.Places.Placed(heading)?.Start;

    /// <summary>A deep link to what is in the middle of the page, to find it again later, after the document has been written in.</summary>
    public ContentPath Reference() => _engine.Places.Reference(Seen);

    /// <summary>
    /// Brings the heading whose headings above it say <paramref name="titlePath"/> to the middle of the page (<see cref="ContentPlaces.Titled"/>),
    /// as a place gone to is brought. Nothing, where there is none. Done once the page is laid out, since the headings are the outline of what was laid.
    /// </summary>
    public void ScrollToHeading(IReadOnlyList<string>? titlePath)
    {
        if (titlePath is not { Count: > 0 } titles) return;

        Dispatcher.UIThread.Post(() => _engine.Places.Titled(titles), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Where the page stands: the character of the source that the first thing it has not scrolled past was drawn from
    /// (<see cref="ContentEngine.ShownFrom"/>), or -1 before there is a laid-out page to be anywhere in.
    /// </summary>
    public int ShownFrom => _shown.Bounds.Height <= 0 ? -1 : _engine.View.ShownFrom;

    /// <summary>
    /// Where what the page shows ends: the character of the source the first thing below it was drawn from, or the end of the document where
    /// nothing is (<see cref="ContentEngine.ShownUntil"/>) — -1 before there is a laid-out page.
    /// </summary>
    public int ShownUntil => _shown.Bounds.Height <= 0 ? -1 : _engine.View.ShownUntil(_shown.Bounds.Height);

    /// <summary>
    /// Puts the character at <paramref name="offset"/> at the top of the page, which is what <see cref="ShownFrom"/> then reads back
    /// (<see cref="ContentEngine.StandFrom"/>).
    /// </summary>
    public bool ShowFrom(int offset)
    {
        if (offset < 0 || _shown.Bounds.Height <= 0) return false;
        if (_engine.View.StandFrom(offset) is not { } at) return false;

        // Content shown whole has whatever holds it bring the place onto its screen.
        if (!_engine.View.Scrolls) HolderBrings(at);

        return true;
    }

    /// <summary>
    /// Puts what was laid for the part of the source starting at <paramref name="start"/> at the top of the page, <paramref name="below"/> of it
    /// scrolled past, in the content's own units — where a PDF's page, and a height on it, are gone to (<see cref="ContentView.StandOn"/>).
    /// </summary>
    public bool ShowOn(int start, double below = 0)
    {
        if (start < 0 || _shown.Bounds.Height <= 0) return false;
        if (_engine.View.StandOn(start, below) is not { } at) return false;

        // Content shown whole has whatever holds it bring the place onto its screen.
        if (!_engine.View.Scrolls) HolderBrings(at);

        return true;
    }

    /// <summary>
    /// Brings <paramref name="box"/>, in the content's own units, onto the screen: scrolled to the top of the view where the content scrolls
    /// itself, and brought onto the screen of whatever holds it where it is shown whole — what a link asked to come into view asks.
    /// </summary>
    internal void BringOnto(LayoutRect box)
    {
        if (box.IsEmpty) return;

        if (_engine.View.Scrolls) _engine.View.ScrollTo(Math.Max(0, box.Top));
        else HolderBrings(box);
    }

    /// <summary>Has whatever holds content shown whole bring <paramref name="box"/>, in the content's own units, onto its screen at its next layout pass.</summary>
    private void HolderBrings(LayoutRect box)
    {
        _shown.BringIntoView(_shown.FromContent(box));
        PageMoving();
    }

    /// <summary>How much of the content the page shows, in the content's own units.</summary>
    private LayoutSize Seen => new(_shown.Bounds.Width, _shown.Bounds.Height);

    /// <summary>
    /// The stretch of source the block holding <paramref name="offset"/> was written as, or nothing where no block holds it. Two showings of a
    /// document agree about blocks whatever else they disagree about, so it is what a page holding both of them pairs them by.
    /// </summary>
    public (int Start, int Length) BlockAt(int offset) => _engine.Places.BlockAt(offset) is { } block ? (block.Start, block.Length) : default;

    /// <summary>Whether the whole of this page's drawing of <paramref name="block"/> stands on the page at once (<see cref="ContentEngine.ShowsWhole"/>).</summary>
    public bool ShowsWhole((int Start, int Length) block) => _shown.Bounds.Height > 0 && _engine.View.ShowsWhole(block, Seen.Height);

    /// <summary>Whether every row <paramref name="stretch"/> of the source is drawn on stands on the page at once (<see cref="ContentEngine.ShowsAtOnce"/>).</summary>
    public bool ShowsAtOnce((int Start, int Length) stretch) => _shown.Bounds.Height > 0 && _engine.View.ShowsAtOnce(stretch, Seen.Height);

    /// <summary>
    /// The stretch of source the block after the one holding <paramref name="offset"/> was written as, or nothing where none follows it. See
    /// <see cref="ShowsWhole"/> for when a page wants it rather than the block itself.
    /// </summary>
    public (int Start, int Length) BlockAfter(int offset) => _engine.Places.BlockAfter(offset) is { } block ? (block.Start, block.Length) : default;
}
