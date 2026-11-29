using System;
using System.Collections.Generic;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// Looking for something in the content and going from one place it is to the next — what was looked for, where it was found and which
/// place is being looked at, held here for as long as the engine shows the content.
/// <para>
/// <strong>Looking is done in the source and never in the drawing.</strong> The parser only ever copies, so the source is the one place the
/// words are whole; the offsets come back out of it and the laid tree turns them into places on the page (<see cref="MarkdownFind"/>).
/// Nothing in the tree is changed to mark what was found — the view's marks wash it at paint time — so stopping a search is a repaint; and
/// what was looked for is asked again of the document each time it is laid again, so a search survives writing too.
/// </para>
/// </summary>
public sealed class ContentFinder
{
    private readonly ContentEngine _engine;

    /// <summary>
    /// What was looked for and found, a place at a time — the shared search over a document held whole, washed over the view by its own
    /// marks and gone to by bringing each place onto the page. Made the first time anything is looked for.
    /// </summary>
    private PlaceFind? _finding;

    internal ContentFinder(ContentEngine engine) => _engine = engine;

    private PlaceFind Finding => _finding ??= new PlaceFind(() => _engine.State.Document, () => _engine.Editor.Found, place => _engine.ShowPlace(place));

    /// <summary>Everywhere the document says what was looked for, in the order a reader comes to them.</summary>
    public IReadOnlyList<(int Start, int Length)> Found => _finding?.Places ?? [];

    /// <summary>Which of them is being looked at, or -1 for none.</summary>
    public int At => _finding?.At ?? -1;

    /// <summary>
    /// Looks for <paramref name="term"/> and goes to the first place it is — both where it is written and where it is only drawn, which is
    /// what a reader means by what the page says.
    /// </summary>
    public int Word(string? term) => Finding.Find(() => _engine.ReadsAsDrawn
        ? MarkdownFind.Drawn(_engine.DrawnWords, term)
        : MarkdownFind.In(_engine.Laid, _engine.State.Document.ToString(), term));

    /// <summary>
    /// The same, for a question more complicated than a word — what a search box worked out — going to the first place at or after
    /// <paramref name="from"/> in the source, and round to the first where none is. Content laid line by line — code, text — is searched a
    /// line at a time, and after an edit only on the lines it touched (<see cref="ContentSearch"/>).
    /// </summary>
    public int In(Func<string, IReadOnlyList<(int Index, int Length)>>? occurrences, int from = 0) =>
        _engine.Lined && occurrences is { } inLines
            ? Finding.Find(new LineQuery(inLines), from)
            : Finding.Find(() => _engine.ReadsAsDrawn
                ? _engine.DrawnWords.Every(occurrences)
                : MarkdownFind.In(_engine.Laid, _engine.State.Document.ToString(), occurrences), from);

    /// <summary>
    /// What was found, found again in the document as it now reads — written in here, written in somewhere else, taken back — with the one
    /// being looked at kept to where its place went. Nothing is scrolled to or picked out: the reader is writing, not looking. Done before
    /// anything is told the content was laid, so whoever reads what was found then reads it as it is; and only where the document is another
    /// version than the one searched, so laying out again to scroll costs nothing.
    /// </summary>
    internal void Refind() => _finding?.Refind();

    /// <summary>Narrows what is shown to the places named by their order in <see cref="Found"/>, and says how many are left.</summary>
    public int Restrict(IReadOnlySet<int> keep) => Finding.Restrict(keep);

    /// <summary>
    /// Shows <paramref name="places"/>, which a host found itself, with the one at <paramref name="at"/> the one being looked at — moving
    /// nothing, since the host says when to go to one. They are carried through each edit, not found again: the host found them.
    /// </summary>
    public void Show(IReadOnlyList<(int Start, int Length)> places, int at) => Finding.Show(places, at);

    /// <summary>The next place, coming back round to the first.</summary>
    public bool Next() => Finding.Next();

    /// <summary>The one before, coming back round to the last.</summary>
    public bool Previous() => Finding.Previous();

    /// <summary>Steps to the next place (<paramref name="delta"/> of one or more) or the one before.</summary>
    public void Step(int delta) => Finding.Step(delta >= 0 ? +1 : -1);

    /// <summary>Stops looking, which is a repaint and nothing else.</summary>
    public void Stop() => _finding?.Clear();

    /// <summary>
    /// What a place found reads as, for a host listing them — the line it is on, tidied; and, for a page read as what it draws, what it
    /// draws there, since its source is formatting nobody would recognise.
    /// </summary>
    public string Preview(int at)
    {
        if (at < 0 || at >= Found.Count) return string.Empty;

        var (start, _) = Found[at];

        if (_engine.ReadsAsDrawn) return _engine.DrawnWords.LineAt(start);
        var document = _engine.State.Document;
        var (from, length) = MarkdownFind.Line(document, MarkdownFind.LineAt(document, start));

        return document.Slice(from, length).Trim();
    }

    /// <summary>
    /// How far down the document each place found is, from nought at the top to one at the bottom — for a strip beside the scrollbar
    /// marking where they are. Every place has its mark, since the reader is told how many were found and each of them is somewhere.
    /// </summary>
    public IReadOnlyList<double> MarkPositions()
    {
        var height = _engine.Laid.Size.Height;
        var found = Found;
        if (height <= 0 || found.Count == 0) return [];

        var positions = new double[found.Count];
        for (var at = 0; at < found.Count; at++) positions[at] = Math.Clamp(_engine.Standing(found[at]) / height, 0, 1);

        return positions;
    }
}
