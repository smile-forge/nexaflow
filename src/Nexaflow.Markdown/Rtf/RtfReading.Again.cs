using System.Runtime.CompilerServices;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Rtf;

/// <summary>
/// Reading a document again after a change, as little of it as the change can reach. A reading that keeps what it reads keeps, for each block
/// it reads, what a reading starting there starts from (<see cref="Resumed"/>) — wherever one can (<see cref="Settled"/>). Read again, it
/// starts at the nearest such block before the change, every block before that handed back as it was, and once it stands settled past what the
/// change wrote, where a block it was read as starts, with every count as it stood there, it joins on to what it was read as: every block from
/// there is the very block it was, an origin saying no offset, and it says which blocks it read again (<see cref="SyntaxChange"/>).
/// </summary>
internal sealed partial class RtfReading
{
    /// <summary>What a reading keeping what it reads kept of each tree it made, by the tree.</summary>
    private static readonly ConditionalWeakTable<ContentNode, RtfUnitKept> KeptUnits = new();

    /// <summary>Whether it keeps what it reads by the tree it makes (<see cref="KeptUnits"/>).</summary>
    private readonly bool _keeping;

    /// <summary>
    /// For each block read, what a reading starting there starts from — null for the first, which starts where the reading did, and for one
    /// starting where no reading can — and, standing settled after the last, what a block read next starts from.
    /// </summary>
    private readonly List<RtfResume?> _begun = [];

    /// <summary>What it reads again against, where it is a reading again (<see cref="Again"/>).</summary>
    private readonly Rereading? _again;

    /// <summary>What a reading kept of a tree it made: for each of its blocks what a reading starting there starts from, and where it stopped and what it stopped in.</summary>
    private sealed record RtfUnitKept(RtfResume?[] Begun, int? Stopped, RtfResume? Ended);

    /// <summary>
    /// What a reading again reads against: the tree read before, what was kept of it, where each of its blocks starts and where the last ends,
    /// the first block read again, and where the change wrote — counted as the tree read before has it, and how much longer the source is.
    /// </summary>
    private sealed record Rereading(ContentNode Before, RtfUnitKept Kept, int[] Starts, int First, (int From, int To, int By) Written);

    /// <summary>
    /// <paramref name="source"/> read again against <paramref name="again"/>, from <paramref name="resume"/> where its first block read again
    /// starts — every block before that handed back as it was.
    /// </summary>
    private RtfReading(string source, RtfResume? resume, Rereading again)
        : this(source, 0, resume, keeping: true)
    {
        _again = again;
        _at = _frame = again.Starts[again.First];

        for (var block = 0; block < again.First; block++)
        {
            _blocks.Add(again.Before.Children[block]);
            _begun.Add(again.Kept.Begun[block]);
        }
    }

    /// <summary>
    /// <paramref name="source"/>, read before as <paramref name="before"/> from <paramref name="begun"/> and changed since where
    /// <paramref name="written"/> says — counted from where it starts, the stretch written over as it was and how much longer it now is — read
    /// again from the nearest block before the change a reading can start at, and joined on to what it was read as where it reads on as it did;
    /// stopping and ending as a reading from nothing does (<see cref="Read"/>). Null where nothing was kept of <paramref name="before"/>.
    /// </summary>
    public static ContentParse? Again(string source, RtfResume? begun, ContentNode before, (int From, int To, int By) written, int softMaxLength,
                                      bool ends)
    {
        if (!KeptUnits.TryGetValue(before, out var kept) || kept.Begun.Length != before.Children.Count) return null;

        var blocks = before.Children;
        var starts = new int[blocks.Count + 1];
        for (var at = 0; at < blocks.Count; at++) starts[at + 1] = starts[at] + blocks[at].Width;

        // The last block starting before where the change wrote: a letter written where a block starts runs on into the control word ending
        // the one before it. Then back to the nearest a reading can start at.
        var first = 0;
        while (first + 1 < blocks.Count && starts[first + 1] < written.From) first++;
        while (first > 0 && kept.Begun[first] is null) first--;

        return new RtfReading(source, first == 0 ? begun : kept.Begun[first], new Rereading(before, kept, starts, first, written)).Read(softMaxLength, ends);
    }

    /// <summary>
    /// Keeps, for the block read next, what a reading starting there starts from, where the reading stands <paramref name="settled"/> — and
    /// nothing for each block read since that started where no reading could.
    /// </summary>
    private void Began(bool settled)
    {
        while (_begun.Count < _blocks.Count) _begun.Add(null);
        if (settled && _begun.Count == _blocks.Count) _begun.Add(Resumed());
    }

    /// <summary>
    /// <paramref name="read"/>, what this reading came to, kept by its tree where it keeps what it reads — and, read again, saying it read
    /// again every block from the first it started at.
    /// </summary>
    private ContentParse Handed(ContentParse read)
    {
        if (!_keeping) return read;

        while (_begun.Count < _blocks.Count) _begun.Add(null);

        var begun = new RtfResume?[_blocks.Count];
        _begun.CopyTo(0, begun, 0, begun.Length);
        KeptUnits.AddOrUpdate(read.Tree, new RtfUnitKept(begun, read.Stopped, read.Resume as RtfResume));

        return _again is not { } again
            ? read
            : read with { Change = new SyntaxChange(again.Before, [ChildChange.Spliced(again.First, again.Before.Children.Count - again.First, _blocks.Count - again.First)]) };
    }

    /// <summary>
    /// Read again and standing settled at <paramref name="at"/>, the reading joined on to what it was read as before: where that is past what
    /// the change wrote and a block read before starts there, with every count standing as it stood there — so every block from it is the very
    /// block it was, and the reading stops and ends where that one did. A reading before that read to the end of the document is joined only by
    /// one that can see the end too (<paramref name="ends"/>). Null where it cannot be joined there.
    /// </summary>
    private ContentParse? Joined(int at, bool ends)
    {
        var again = _again!;
        var (_, to, by) = again.Written;
        var old = again.Before.Children;

        var was = at - by;
        if (was < to) return null;

        var block = Array.BinarySearch(again.Starts, 0, old.Count, was);
        if (block <= again.First) return null;
        if (again.Kept.Begun[block] is not { } stood || !_begun[^1]!.ReadsOnAs(stood)) return null;
        if (again.Kept.Stopped is null && !ends) return null;

        var made = new ContentNode[_blocks.Count + old.Count - block];
        var begun = new RtfResume?[made.Length];
        _blocks.CopyTo(made);
        _begun.CopyTo(0, begun, 0, _blocks.Count);

        for (var kept = block; kept < old.Count; kept++)
        {
            made[_blocks.Count + kept - block] = old[kept];
            begun[_blocks.Count + kept - block] = again.Kept.Begun[kept];
        }

        var tree = new BlockNode(RtfParser.Language, made, offset: again.Before.Offset);
        var stopped = again.Kept.Stopped + by;
        KeptUnits.AddOrUpdate(tree, new RtfUnitKept(begun, stopped, again.Kept.Ended));

        return new ContentParse(tree)
        {
            Stopped = stopped,
            Resume = again.Kept.Ended,
            Change = new SyntaxChange(again.Before, [ChildChange.Spliced(again.First, block - again.First, _blocks.Count - again.First)]),
        };
    }
}
