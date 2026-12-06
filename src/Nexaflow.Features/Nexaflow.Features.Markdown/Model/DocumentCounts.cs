using Nexaflow.Markdown.Editing;

namespace Nexaflow.Features.Markdown.Model;

/// <summary>
/// How many words and lines a document holds, as a footer reports them — kept in step with the document as it is written rather than counted
/// again from the start, so a keystroke costs what it touched whatever the document holds.
/// </summary>
public sealed class DocumentCounts
{
    /// <summary>Words: runs of characters that are not white space.</summary>
    public int Words { get; private set; }

    /// <summary>
    /// Lines. A trailing newline ends the last line rather than starting an empty one — the same count File.ReadAllLines gives, and what every
    /// editor puts in its footer. The text is normalised to <c>\n</c> on load, so this counts those.
    /// </summary>
    public int Lines { get; private set; }

    /// <summary>Line ends counted, carried through each change.</summary>
    private int _newlines;

    /// <summary>
    /// Counts <paramref name="text"/> afresh, in one pass: "words" is the number of whitespace-to-text turns, which one pass answers without
    /// the array a split would make.
    /// </summary>
    public void Count(string text)
    {
        var words = 0;
        var newlines = 0;
        var inWord = false;

        foreach (var c in text)
        {
            if (c == '\n') newlines++;

            if (char.IsWhiteSpace(c)) inWord = false;
            else if (!inWord) { inWord = true; words++; }
        }

        Words = words;
        _newlines = newlines;
        Lines = LinesOf(text.Length, newlines, text.Length > 0 && text[^1] == '\n');
    }

    /// <summary>
    /// The counts carried through <paramref name="change"/>. A write changes whether a word starts only at the characters it wrote and the one
    /// just after them, and the lines only by the line ends it wrote and wrote over — so only those are counted again. Content loaded whole, or
    /// several stretches written at once, is counted afresh.
    /// </summary>
    public void Carry(ContentSourceChange change)
    {
        if (change.Kind == ContentChangeKind.Loaded || change.Change.Writes is not [var write])
        {
            Count(change.After.Document.ToString());
            return;
        }

        var (was, now) = (change.Before.Document, change.After.Document);

        Words += WordsStarting(now, write.Start, Math.Min(now.Length, write.Start + write.Text.Length + 1))
               - WordsStarting(was, write.Start, Math.Min(was.Length, write.End + 1));

        _newlines += write.Text.Count(c => c == '\n') - was.Slice(write.Start, write.Length).Count(c => c == '\n');
        Lines = LinesOf(now.Length, _newlines, now.Length > 0 && now[now.Length - 1] == '\n');
    }

    /// <summary>How many words start among the characters of <paramref name="document"/> from <paramref name="from"/> up to <paramref name="to"/>.</summary>
    private static int WordsStarting(ContentDocument document, int from, int to)
    {
        var words = 0;

        for (var at = from; at < to; at++)
            if (!char.IsWhiteSpace(document[at]) && (at == 0 || char.IsWhiteSpace(document[at - 1]))) words++;

        return words;
    }

    /// <summary>How many lines a text of <paramref name="length"/> characters holding <paramref name="newlines"/> line ends is.</summary>
    private static int LinesOf(int length, int newlines, bool endsWithNewline) => length == 0 ? 0 : newlines + (endsWithNewline ? 0 : 1);
}
