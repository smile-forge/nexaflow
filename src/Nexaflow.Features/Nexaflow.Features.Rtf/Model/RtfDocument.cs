using System.Globalization;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Rtf.Reading;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Search;

namespace Nexaflow.Features.Rtf.Model;

/// <summary>
/// A rich-text file as it was last read: the RTF it holds, exactly as the file holds it — what the surface draws — and beside it the words
/// that RTF draws, a paragraph to a line and a table's cells a tab apart, which are what it is counted, read and searched by. A file that
/// does not open as RTF is held as one, with no words, so the page can say why it draws nothing.
/// <para>
/// Nothing here is the page's: no view, no shell, no thread. Read once, it does not change; a change to the file is a new one read.
/// </para>
/// </summary>
public sealed class RtfDocument
{
    /// <summary>Nothing read yet.</summary>
    public static RtfDocument Empty { get; } = new(string.Empty, isRtf: true, string.Empty, 0);

    private IReadOnlyList<string>? _paragraphs;

    private RtfDocument(string source, bool isRtf, string words, long bytes)
    {
        Source = source;
        IsRtf = isRtf;
        Words = words;
        Bytes = bytes;
        WordCount = Counted(words);
        ParagraphCount = words.Length == 0 ? 0 : words.Count(c => c == '\n') + 1;
    }

    /// <summary>
    /// The document at <paramref name="path"/>, read through the runtime's file system — on disk, in an archive or on a location — as the RTF
    /// reader takes it: each byte one character (<see cref="RtfDocumentFile"/>). Reads and parses on the calling thread, so the page calls it
    /// off the UI thread.
    /// </summary>
    public static async Task<RtfDocument> ReadAsync(IVirtualFileSystem vfs, string path, CancellationToken ct = default)
    {
        var source = await RtfDocumentFile.ReadAsync(vfs, path, ct: ct).ConfigureAwait(false);
        return Of(source);
    }

    /// <summary>The document <paramref name="source"/> is: its words when it opens as RTF, none when it does not.</summary>
    public static RtfDocument Of(string source) =>
        RtfDocumentFile.IsRtf(source)
            ? new RtfDocument(source, isRtf: true, RtfParser.Text(source), source.Length)
            : new RtfDocument(source, isRtf: false, string.Empty, source.Length);

    /// <summary>The document as RTF, exactly as the file holds it.</summary>
    public string Source { get; }

    /// <summary>Whether the file opens as an RTF document — <c>{\rtf</c> — which is what every reader goes by.</summary>
    public bool IsRtf { get; }

    /// <summary>The words the document draws, a paragraph to a line and a table's cells a tab apart; empty when it is not RTF.</summary>
    public string Words { get; }

    /// <summary>The size of the file read, in bytes — one character each, as it is read.</summary>
    public long Bytes { get; }

    /// <summary>Words: runs of anything that is not white space.</summary>
    public int WordCount { get; }

    /// <summary>Paragraphs: the lines of <see cref="Words"/>.</summary>
    public int ParagraphCount { get; }

    /// <summary>The words a paragraph at a time, in order — split once, the first time they are asked for.</summary>
    public IReadOnlyList<string> Paragraphs => _paragraphs ??= Words.Length == 0 ? [] : Words.Split('\n');

    /// <summary>
    /// Each paragraph holding a match, by its number — the numbering the assistant reads paragraphs by — no more than <paramref name="cap"/>
    /// of them handed back, every one counted.
    /// </summary>
    public SearchOutcome Search(TextSearchMatcher matcher, int cap, CancellationToken ct)
    {
        var hits = new List<SearchHit>();
        var total = 0;

        foreach (var line in matcher.ScanLines(Words))
        {
            ct.ThrowIfCancellationRequested();
            total++;

            if (hits.Count < cap)
                hits.Add(new SearchHit(line.Index.ToString(CultureInfo.InvariantCulture), $"paragraph {line.Index + 1}", line.Text.Trim()));
        }

        return total == 0 ? SearchOutcome.None() : SearchOutcome.Found(hits, total);
    }

    /// <summary>Words, as the footer counts them: runs of anything that is not white space, counted in one pass.</summary>
    private static int Counted(string text)
    {
        var words = 0;
        var inWord = false;

        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c)) inWord = false;
            else if (!inWord)
            {
                inWord = true;
                words++;
            }
        }

        return words;
    }
}
