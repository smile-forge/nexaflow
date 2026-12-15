using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Prose;

/// <summary>
/// One document's reading, read again as it is written (<see cref="MarkdownParser.Parsing"/>, <see cref="MarkdownParser.Windowed"/>).
///
/// <para>
/// <strong>Each of the document's own blocks is an origin</strong> its pieces count from, saying no place of its own, and what stands between
/// two of them follows the piece before it: a block read before is the very block it was wherever it now stands, whether written exactly as
/// it was (<see cref="MarkdownBlocks"/>) or moved along by writing before it.
/// </para>
/// <para>
/// <strong>Read again, it reads only what a change can reach.</strong> A reading keeps, for each block a reading could start at — one a line
/// started with nothing but the document open behind it, where a document read a stretch at a time stops (<see cref="MarkdownScanner"/>) — what
/// stands in front of it on its line (<see cref="MarkdownRead"/>). Every character before the line a change starts on is as it was, so the
/// nearest such block whose own line ends before that one starts as it did, and the reading starts there, every block before it handed back as
/// it was. Once it stands where such a block starts past what the change wrote, where a block it was read as started with the same in front of
/// it, everything after reads as it did: it joins on to those blocks, the very ones they were, and says which blocks it read again
/// (<see cref="SyntaxChange"/>).
/// </para>
/// </summary>
internal sealed class MarkdownReading
{
    /// <summary>What each block read last was read as, by what it was written as.</summary>
    private readonly MarkdownBlocks _blocks = new();

    /// <summary>
    /// A stretch of a document read a stretch at a time (<see cref="ContentStretch"/>) — read again from the nearest block before the change
    /// where it is one read before (<see cref="ContentStretch.ReadBefore"/>).
    /// </summary>
    public ContentParse Stretched(ContentStretch stretch)
    {
        var source = stretch.Window;

        // A window short of the end of the reading may end part-way through a line, which says nothing yet about the line it is the start of:
        // only the lines it holds whole are read, and where it holds none there is nothing to read until it is longer.
        var whole = source.Length;
        if (!stretch.Ends)
        {
            whole = source.LastIndexOf('\n') + 1;
            if (whole == 0) return NeedsMore();
        }

        // What stands in front of the block a stretch starts with on its line: what the stretch before stopped in.
        var indent = stretch.Resume as string ?? string.Empty;
        var soft = Math.Max(stretch.SoftMaxLength, 1);
        var document = stretch.From == 0;

        return stretch.ReadBefore is { } before && stretch.WrittenSince is { } written
               && this.Again(source, whole, indent, document, before, written, soft, stretch.Ends) is { } again
            ? again
            : this.Read(source, whole, indent, document, soft, stretch.Ends);
    }

    /// <summary>Where a reading of <paramref name="source"/> stands: where it starts, or nowhere where there is nothing to read.</summary>
    private static int? Stands(string source) => source.Length > 0 ? 0 : null;

    /// <summary>
    /// <paramref name="source"/> up to <paramref name="whole"/> read from nothing, after <paramref name="indent"/> — stopping, past
    /// <paramref name="soft"/> where it says one, at the first block a reading could start at.
    /// </summary>
    /// <param name="whole">Where the lines it holds whole end: its end, unless it is short of the end of the document.</param>
    /// <param name="indent">What stands in front of its first character on its line.</param>
    /// <param name="document">Whether it is the document's own from its first character, which is the one thing front matter needs to know.</param>
    /// <param name="ends">Whether it reaches the end of the document: short of it, a reading stopping nowhere needs more to read.</param>
    public ContentParse Read(string source, int whole, string indent, bool document, int? soft, bool ends)
    {
        var settled = new List<int>();
        var scanned = MarkdownScanner.Scan(MarkdownLines.After(indent, source, 0, whole), document, (line, start) =>
        {
            settled.Add(start);
            return soft is { } past && line.Start >= past;
        }, out var stopped);

        // Read to the end of the window with something still open, or with nothing yet past which a block could start: what comes next is
        // still to be seen.
        if (stopped is null && !ends) return NeedsMore();

        var end = stopped ?? whole;
        var blocks = this.Blocks(scanned, source, indent, 0, end) ?? [ContentNode.Shown(source[..end], offset: 0)];
        var ended = stopped is { } at ? Lead(source, at) : null;

        return new ContentParse(new MarkdownRead(blocks, Stands(source), Leads(blocks, settled, source, 0, null), stopped, ended)) { Stopped = stopped, Resume = ended };
    }

    /// <summary>
    /// <paramref name="source"/> up to <paramref name="whole"/>, read before as <paramref name="before"/> and changed since where
    /// <paramref name="written"/> says — counted from where it starts, the stretch written over as it was and how much longer it now is — read
    /// again from the nearest block before the change a reading can start at, and joined on to what it was read as where it reads on as it did;
    /// stopping and ending as a reading from nothing does (<see cref="Read"/>). Null where nothing was kept of <paramref name="before"/>, or where
    /// a reading from nothing has more to say: what it read does not print as what was written, or it needs more to read.
    /// </summary>
    public ContentParse? Again(string source, int whole, string indent, bool document, ContentNode before, (int From, int To, int By) written,
                               int? soft, bool ends)
    {
        if (before is not MarkdownRead read || read.Leads.Length != before.Children.Count) return null;

        var blocks = before.Children;
        var starts = new int[blocks.Count + 1];
        for (var at = 0; at < blocks.Count; at++) starts[at + 1] = starts[at] + blocks[at].Width;

        // Every character before the line the change starts on is as it was, and so is how a block whose own line ends before that one starts:
        // the nearest of those a reading can start at is where this one does.
        var changed = Math.Clamp(written.From, 0, whole);
        var opens = changed > 0 ? source.LastIndexOf('\n', changed - 1) + 1 : 0;
        var first = 0;
        for (var at = 1; at < blocks.Count && starts[at] < opens; at++)
            if (read.Leads[at] is not null) first = at;

        var from = starts[first];
        var settled = new List<int>();
        int? joined = null;

        var scanned = MarkdownScanner.Scan(MarkdownLines.After(first == 0 ? indent : read.Leads[first]!, source, from, whole), document && first == 0,
            (line, start) =>
            {
                settled.Add(start);
                if (Joins(read, starts, first, source, start, written, ends) is { } block)
                {
                    joined = block;
                    return true;
                }

                return soft is { } past && line.Start >= past;
            }, out var stopped);

        if (stopped is null && !ends) return null;

        var end = stopped ?? whole;
        if (this.Blocks(scanned, source, indent, from, end) is not { } made) return null;

        var last = joined ?? blocks.Count;

        // A piece read again that says exactly what the piece standing there said is that piece, and is not said to have changed: the block before
        // a change read again only because a first line can make it something else, and the space round what was written.
        var (head, tail) = (0, 0);
        while (head < made.Length && head < last - first && SaysAsBefore(blocks[first + head], ref made[head])) head++;
        while (tail < made.Length - head && tail < last - first - head && SaysAsBefore(blocks[last - 1 - tail], ref made[^(tail + 1)])) tail++;
        var children = new ContentNode[first + made.Length + blocks.Count - last];
        var leads = new string?[children.Length];
        var again = Leads(made, settled, source, from, first == 0 ? null : read.Leads[first]);

        for (var at = 0; at < first; at++) (children[at], leads[at]) = (blocks[at], read.Leads[at]);
        made.CopyTo(children, first);
        again.CopyTo(leads, first);
        for (var at = last; at < blocks.Count; at++) (children[first + made.Length + at - last], leads[first + made.Length + at - last]) = (blocks[at], read.Leads[at]);

        var (stops, ended) = joined is null ? (stopped, stopped is { } stoppedAt ? Lead(source, stoppedAt) : null) : (read.Stopped + written.By, read.Ended);

        return new ContentParse(new MarkdownRead(children, Stands(source), leads, stops, ended))
        {
            Stopped = stops,
            Resume = ended,
            Change = new SyntaxChange(before, head + tail == made.Length && made.Length == last - first
                ? []
                : [ChildChange.Spliced(first + head, last - first - head - tail, made.Length - head - tail)]),
        };
    }

    /// <summary>
    /// Whether <paramref name="now"/>, read again, says exactly what <paramref name="was"/> said where it stood: the very piece, as a block written as
    /// it was is handed back (<see cref="MarkdownBlocks"/>), or the same characters between blocks — which are then made <paramref name="was"/>.
    /// </summary>
    private static bool SaysAsBefore(ContentNode was, ref ContentNode now)
    {
        if (ReferenceEquals(was, now)) return true;

        if (was is not { IsLeaf: true, IsOrigin: true, Offset: null } || now is not { IsLeaf: true, IsOrigin: true, Offset: null }
            || was.Kind != now.Kind || was.Role != now.Role || was.Trouble != now.Trouble || !string.Equals(was.Text, now.Text, StringComparison.Ordinal)) return false;

        now = was;
        return true;
    }

    /// <summary>
    /// The block of <paramref name="read"/> a reading again, standing where a reading could start at <paramref name="start"/>, joins on to: one
    /// starting there past what the change wrote, counted as it was, that a reading could start at with the same standing in front of it on its
    /// line — so everything from it on reads as it did — or null where none does. A reading that read to the end of what it was handed is joined
    /// only by one that can see the end too (<paramref name="ends"/>).
    /// </summary>
    private static int? Joins(MarkdownRead read, int[] starts, int first, string source, int start, (int From, int To, int By) written, bool ends)
    {
        var was = start - written.By;
        if (was < written.To || (read.Stopped is null && !ends)) return null;

        var block = Array.BinarySearch(starts, 0, read.Leads.Length, was);
        if (block <= first || read.Leads[block] is not { } lead) return null;

        var opens = start - lead.Length;
        return opens > 0 && source[opens - 1] == '\n' && source.AsSpan(opens, lead.Length).SequenceEqual(lead) ? block : null;
    }

    /// <summary>
    /// The blocks <paramref name="scanned"/> found from <paramref name="start"/> to <paramref name="end"/> of <paramref name="source"/>, each read
    /// and an origin — or null where what was cut out of the source does not print as it, and is no reading of it.
    /// </summary>
    private ContentNode[]? Blocks(ScannedBlock scanned, string source, string indent, int start, int end)
    {
        var cut = new Cut(source, start, end);
        var parts = new List<ContentNode>();

        MarkdownParser.Split(scanned.Children, parts, cut, alone: true);
        cut.Gap(parts, end, alone: true);

        return ContentNode.Branch(Kinds.Block, parts, Roles.Element, start).Prints(source, start, end) ? _blocks.Read(parts, source, indent, start) : null;
    }

    /// <summary>
    /// For each of <paramref name="blocks"/>, standing one after another from <paramref name="start"/>, what stands in front of it on its line where
    /// a reading could start at it — where it starts at one of <paramref name="settled"/> — and for the first, <paramref name="first"/>.
    /// </summary>
    private static string?[] Leads(ContentNode[] blocks, List<int> settled, string source, int start, string? first)
    {
        var leads = new string?[blocks.Length];
        var (at, next) = (start, 0);

        for (var index = 0; index < blocks.Length; index++)
        {
            while (next < settled.Count && settled[next] < at) next++;

            if (index == 0) leads[index] = first;
            else if (next < settled.Count && settled[next] == at && blocks[index].Role != Roles.Trivia) leads[index] = Lead(source, at);

            at += blocks[index].Width;
        }

        return leads;
    }

    /// <summary>What stands in front of <paramref name="at"/> on its line.</summary>
    private static string Lead(string source, int at) => at == 0 ? string.Empty : source[(source.LastIndexOf('\n', at - 1) + 1)..at];

    /// <summary>A window that holds nothing yet to read.</summary>
    private static ContentParse NeedsMore() => new(new BlockNode(MarkdownParser.Language, [])) { NeedsMore = true };
}
