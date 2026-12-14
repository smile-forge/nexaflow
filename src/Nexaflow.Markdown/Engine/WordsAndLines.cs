using System;

using Nexaflow.Markdown.Editing;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// How many words and lines a source holds, as its parser says them for a footer (<see cref="SourceStats"/>): counted once, when first asked,
/// then carried through each change the parser writes — so a keystroke costs what it touched whatever the source holds.
/// </summary>
internal sealed class WordsAndLines
{
    /// <summary>The version of the source the counts are of, or nothing before anything was counted.</summary>
    private long? _version;

    /// <summary>Words: runs of characters that are not white space.</summary>
    private int _words;

    /// <summary>Line ends.</summary>
    private int _newlines;

    /// <summary>
    /// The words and lines <paramref name="source"/> holds: carried, where the counts are of it, else counted afresh. A trailing line end ends
    /// the last line rather than starting an empty one — what every editor's footer says.
    /// </summary>
    public SourceStats Of(ContentDocument source)
    {
        if (_version != source.Version) this.Count(source);

        var lines = source.Length == 0 ? 0 : _newlines + (source[source.Length - 1] == '\n' ? 0 : 1);
        return new SourceStats([new SourceStat(SourceStats.Words, _words), new SourceStat(SourceStats.Lines, lines)]);
    }

    /// <summary>
    /// The counts carried from <paramref name="before"/> through <paramref name="change"/> to <paramref name="after"/>. A write changes whether a
    /// word starts only at the characters it wrote and the one just after them, and the lines only by the line ends it wrote and wrote over, so
    /// only those are counted again. Counts of another version, or several stretches written at once, are left to be counted afresh when asked.
    /// </summary>
    public void Carry(ContentDocument before, ContentChange change, ContentDocument after)
    {
        if (_version != before.Version) return;

        if (change.Writes.Count == 0)
        {
            _version = after.Version;
            return;
        }

        if (change.Writes is not [var write])
        {
            _version = null;
            return;
        }

        _words += WordsStarting(after, write.Start, Math.Min(after.Length, write.Start + write.Text.Length + 1))
                - WordsStarting(before, write.Start, Math.Min(before.Length, write.End + 1));
        _newlines += Newlines(write.Text) - Newlines(before.Slice(write.Start, write.Length));
        _version = after.Version;
    }

    /// <summary>The words and paragraphs of <paramref name="drawn"/>, the text a document draws — a paragraph a line — in one pass.</summary>
    public static SourceStats OfDrawn(string drawn)
    {
        var (words, paragraphs, inWord) = (0, drawn.Length == 0 ? 0 : 1, false);

        foreach (var c in drawn)
        {
            if (c == '\n') paragraphs++;

            if (char.IsWhiteSpace(c)) inWord = false;
            else if (!inWord)
            {
                inWord = true;
                words++;
            }
        }

        return new SourceStats([new SourceStat(SourceStats.Words, words), new SourceStat(SourceStats.Paragraphs, paragraphs)]);
    }

    /// <summary>Counts <paramref name="source"/> afresh, a stretch of its characters at a time.</summary>
    private void Count(ContentDocument source)
    {
        var (words, newlines, inWord) = (0, 0, false);

        foreach (var chunk in source.Chunks())
            foreach (var c in chunk.Span)
            {
                if (c == '\n') newlines++;

                if (char.IsWhiteSpace(c)) inWord = false;
                else if (!inWord)
                {
                    inWord = true;
                    words++;
                }
            }

        (_words, _newlines, _version) = (words, newlines, source.Version);
    }

    /// <summary>How many words start among the characters of <paramref name="document"/> from <paramref name="from"/> up to <paramref name="to"/>.</summary>
    private static int WordsStarting(ContentDocument document, int from, int to)
    {
        var words = 0;

        for (var at = from; at < to; at++)
            if (!char.IsWhiteSpace(document[at]) && (at == 0 || char.IsWhiteSpace(document[at - 1]))) words++;

        return words;
    }

    /// <summary>The line ends <paramref name="text"/> holds.</summary>
    private static int Newlines(string text) => text.AsSpan().Count('\n');
}
