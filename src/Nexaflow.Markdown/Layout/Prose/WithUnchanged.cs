
using System.Runtime.CompilerServices;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Layout.Prose;

/// <summary>
/// Which blocks of the document read exactly as they did the last time it was read — the reading made aware of the one
/// before it, so that what was laid for a block last time can be laid again without anybody working out what changed.
///
/// <para>
/// A block is the same when everything the stages before this one hung on it is the same as well as its characters: a
/// link whose definition was edited three paragraphs away, or a heading whose name moved because another heading was
/// added above it, reads as the same characters and is not the same block. So this is the last stage, and it asks of the
/// whole node.
/// </para>
/// <para>
/// What it hangs on the document is a <see cref="LaidBlocks"/>: each block of this reading with the place its layout is
/// kept — the place the same block had last time, or a new one. Where a block stands in the source is not part of the
/// question, because nothing in the tree says where anything stands: a paragraph after the edit is the same paragraph,
/// and what the builder kept for it only has to be moved along.
/// </para>
/// <para>
/// One of these reads one document, time after time; the host that keeps the document keeps it. A document read a unit at a time
/// is worked over a unit at a time, and only the units read again are: the host hands over the blocks of every reading leaving
/// (<see cref="Leaving"/>) before working over what replaces it, and lets go of what was not taken once the laying out is done
/// (<see cref="Settle"/>) — so a block is matched only against the blocks it could have been, and a unit kept costs nothing.
/// Anything the characters do not say — which nodes of a diagram are opened — is the host's to change, and the host says so with
/// <see cref="Forget(ContentNode, Func{ContentNode, bool})"/>, after which those blocks are not the ones they were.
/// </para>
/// </summary>
public sealed class WithUnchanged : IAstStage
{
    /// <summary>The kind of the part the document's blocks are hung on under.</summary>
    public const string Kind = "markdown-unchanged";

    /// <summary>Every block of the readings leaving, by the shape of what it says, with what its layout was kept in — once listed (<see cref="Listed"/>).</summary>
    private readonly Dictionary<int, List<(ContentNode Block, LaidBlock Laid)>> _leaving = [];

    /// <summary>
    /// The blocks of the readings leaving not listed by their shape yet: listed only when a block that is none of them asks to be matched by what it
    /// says (<see cref="Taken"/>), so a reading whose blocks are all found by themselves, or said to be written in, hashes none of what left.
    /// </summary>
    private readonly List<(ContentNode Block, LaidBlock Laid)> _unlisted = [];

    /// <summary>
    /// Every block of the readings leaving, by the block itself, with what its layout was kept in: a block handed back as the very block it was
    /// — a line pooled, a block the parser read as it was — is taken without being walked.
    /// </summary>
    private readonly Dictionary<ContentNode, LaidBlock> _handed = new(ReferenceEqualityComparer.Instance);

    /// <inheritdoc/>
    public string Name => "markdown:unchanged";

    /// <inheritdoc/>
    public ContentNode Run(ContentNode tree) => this.Run(tree, null).Tree;

    /// <summary>
    /// Which blocks of <paramref name="tree"/> read as blocks of the readings leaving did — told, where the stages before could say, which blocks were
    /// written in since the reading before: one written in reads as no block that left, so it is laid afresh without being walked to find one. Told
    /// what changed since the reading this worked over last, and handed that reading over, it follows the change: every block the change left alone
    /// is the block it was, wherever the change moved it, and only the blocks it made again are matched — against the blocks it took out, and
    /// every block of the other readings leaving.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        var before = change is not null && _last is { } last && ReferenceEquals(last.Read, change.Before) ? Held(last.Made) : null;
        var following = before is null ? null : _pending.Find(leaving => ReferenceEquals(Held(leaving), before));

        this.HandedOver(following, change);

        LaidBlocks laid;
        if (following is not null)
        {
            laid = before!.FollowedBy(tree.Children.Count, change!.Children);

            foreach (var made in change.Children)
                for (var at = made.At; at < made.At + made.Inserted; at++)
                    if (this.KeptFor(tree.Children[at], made.Within is not null) is { } kept) laid.Add(at, kept);
        }
        else
        {
            laid = new LaidBlocks(tree.Children.Count);

            for (var at = 0; at < tree.Children.Count; at++)
                if (this.KeptFor(tree.Children[at], change is not null && SyntaxChange.At(change.Children, at) is { Within: not null }) is { } kept)
                    laid.Add(at, kept);
        }

        var holding = tree.Holding(Kind, Roles.Derived, laid);

        // What it hung on the tree stands after every block, and is made again each time.
        var told = change is not null && _last is { } was && ReferenceEquals(was.Read, change.Before)
            ? new SyntaxChange(was.Made, [.. change.Children, ChildChange.Spliced(tree.Children.Count, 1, 1)])
            : null;

        _last = (tree, holding);
        return new StagedTree(holding, told);
    }

    /// <summary>
    /// What is kept for <paramref name="block"/>: what was kept for the very block handed over, a new place for one <paramref name="within"/> which
    /// something was written, or what was kept for a block handed over that says what it says — and nothing for what is not a block.
    /// </summary>
    private LaidBlock? KeptFor(ContentNode block, bool within)
    {
        if (block.IsDerived || block.Role == Roles.Trivia) return null;

        if (_handed.Remove(block, out var kept))
        {
            this.Unlisted(kept);
            return kept;
        }

        if (within) return new LaidBlock(block);

        var shape = Shaped(block);
        return this.Taken(shape, block) ?? new LaidBlock(shape);
    }

    /// <summary>
    /// Hands over the blocks of every reading leaving: of <paramref name="following"/>, the one <paramref name="change"/> is followed from, only the
    /// blocks the change took out — the rest are the blocks they were — and of every other, all of them.
    /// </summary>
    private void HandedOver(ContentNode? following, SyntaxChange? change)
    {
        foreach (var tree in _pending)
        {
            if (Held(tree) is not { } laid) continue;

            if (ReferenceEquals(tree, following))
            {
                var grown = 0;
                foreach (var made in change!.Children)
                {
                    for (var was = made.At - grown; was < made.At - grown + made.Removed; was++) this.Hand(tree, laid, was);
                    grown += made.Inserted - made.Removed;
                }

                continue;
            }

            for (var at = 0; at < tree.Children.Count; at++) this.Hand(tree, laid, at);
        }

        _pending.Clear();
    }

    /// <summary>Hands over the block at <paramref name="at"/> in <paramref name="tree"/>, with what <paramref name="laid"/> kept for it, where it kept any.</summary>
    private void Hand(ContentNode tree, LaidBlocks laid, int at)
    {
        if (at >= tree.Children.Count) return;

        var block = tree.Children[at];
        if (block.IsDerived || block.Role == Roles.Trivia || laid.For(at) is not { } kept) return;

        _unlisted.Add((block, kept));
        _handed.TryAdd(block, kept);
    }

    /// <summary>The tree it was handed last and what it made of it — what the change it is told next was made from, and what it says its own was.</summary>
    private (ContentNode Read, ContentNode Made)? _last;

    /// <summary>Takes <paramref name="kept"/>, taken by its block, out of the blocks handed over by shape, so it is given out once — where it was listed.</summary>
    private void Unlisted(LaidBlock kept)
    {
        if (!kept.HasShape || !_leaving.TryGetValue(kept.Shape, out var alike)) return;

        for (var at = 0; at < alike.Count; at++)
            if (ReferenceEquals(alike[at].Laid, kept))
            {
                alike.RemoveAt(at);
                return;
            }
    }

    /// <summary>Lists by shape every block handed over and not yet listed that is still to be had — none taken by itself since.</summary>
    private void Listed()
    {
        foreach (var (block, laid) in _unlisted)
        {
            if (!_handed.TryGetValue(block, out var still) || !ReferenceEquals(still, laid)) continue;

            if (!_leaving.TryGetValue(laid.Shape, out var alike)) _leaving[laid.Shape] = alike = [];
            alike.Add((block, laid));
        }

        _unlisted.Clear();
    }

    /// <summary>
    /// Hands over the blocks of <paramref name="tree"/>, a reading this worked over that is leaving — a unit read again, or the whole of
    /// a reading read again — so a block of whatever replaces it that reads as one of them is laid as it was. Only said here: the blocks are
    /// handed over when the reading replacing it is worked over, and of the reading that is followed from, only those the change took out.
    /// </summary>
    public void Leaving(ContentNode tree) => _pending.Add(tree);

    /// <summary>The readings leaving, said to be and not handed over yet.</summary>
    private readonly List<ContentNode> _pending = [];

    /// <summary>Lets go of every block handed over that nothing took: the laying out it was handed over for is done.</summary>
    public void Settle() => this.Forget();

    /// <summary>Says that something the characters do not say has changed, so no block handed over is the one it was.</summary>
    public void Forget()
    {
        _pending.Clear();
        _leaving.Clear();
        _unlisted.Clear();
        _handed.Clear();
    }

    /// <summary>
    /// Says that something the characters do not say has changed about the blocks of <paramref name="tree"/>, a reading this worked over,
    /// that <paramref name="which"/> picks out — so none of those is laid as it was, and every other block still is. Says whether any was.
    /// </summary>
    public bool Forget(ContentNode tree, Func<ContentNode, bool> which)
    {
        if (Held(tree) is not { } laid) return false;

        var any = false;

        for (var at = 0; at < tree.Children.Count; at++)
            if (which(tree.Children[at]) && laid.For(at) is { } kept)
            {
                kept.Last = null;
                any = true;
            }

        return any;
    }

    /// <summary>What this hung on <paramref name="tree"/> when it worked it over, or null where it did not.</summary>
    private static LaidBlocks? Held(ContentNode tree)
    {
        // What it hung stands after every block, so it is looked for from the last.
        var children = tree.Children;
        for (var at = children.Count - 1; at >= 0; at--)
        {
            var child = children[at];
            if (!child.IsDerived || child.Kind != Kind) continue;

            foreach (var held in child.Children)
                if (held.Held is LaidBlocks laid) return laid;
        }

        return null;
    }

    /// <summary>What a reading leaving kept for a block written as this one is and reading as it does — each given out once.</summary>
    private LaidBlock? Taken(int written, ContentNode block)
    {
        if (_unlisted.Count > 0) this.Listed();
        if (!_leaving.TryGetValue(written, out var alike)) return null;

        for (var at = 0; at < alike.Count; at++)
        {
            if (!Same(alike[at].Block, block)) continue;

            var (was, kept) = alike[at];
            alike.RemoveAt(at);
            if (_handed.TryGetValue(was, out var handed) && ReferenceEquals(handed, kept)) _handed.Remove(was);

            return kept;
        }

        return null;
    }

    /// <summary>
    /// A number for what a node says: its kinds, roles and characters, all the way down. Two nodes that say the same have the same one, so a
    /// block is only ever compared whole against the few it could be — worked out without printing it, and once for each block made afresh,
    /// since the number goes with what was laid for the block (<see cref="LaidBlock.Shape"/>).
    /// </summary>
    internal static int Shaped(ContentNode node)
    {
        var shape = HashCode.Combine(node.Kind, node.Role, node.Text);

        for (var at = 0; at < node.Children.Count; at++) shape = HashCode.Combine(shape, Shaped(node.Children[at]));

        return shape;
    }

    /// <summary>
    /// Whether two nodes say the same: the same characters in the same shape, and the same things worked out about them.
    /// </summary>
    private static bool Same(ContentNode was, ContentNode now)
    {
        if (ReferenceEquals(was, now)) return true;

        if (was.Kind != now.Kind
            || was.Role != now.Role
            || was.Text != now.Text
            || was.Trouble != now.Trouble
            || !Equals(was.Held, now.Held)
            || was.Children.Count != now.Children.Count) return false;

        for (var at = 0; at < was.Children.Count; at++)
            if (!Same(was.Children[at], now.Children[at])) return false;

        return true;
    }
}
