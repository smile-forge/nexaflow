using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pipeline;

/// <summary>
/// What a parser or a stage changed to make a tree from the one it made before (<see cref="Before"/>): told by what made the change, so
/// what reads the tree next works from where it changed rather than finding it out again.
///
/// <para>
/// <strong>Everything not named here is what it was.</strong> A child no change names stands in the new tree for what the child at the
/// same place in <see cref="Before"/> stood for — the very node, or, for a node holding no characters of its own story, one moved along
/// to where the characters before it now end (<see cref="ContentNode.FurtherOn"/>). A reader of the change takes a child that is the
/// same object as kept, and works over one that is not as itself.
/// </para>
/// <para>
/// <strong>Places are the new tree's.</strong> Each <see cref="ChildChange"/> names a run of one node's children by where it stands now;
/// where a child stood before is where it stands now less what the runs before it, at the same node, grew by (<see cref="Was"/>).
/// </para>
/// <para>
/// A change is told for one tree only: a stage hands one on for what it made only where it can say what that is (<see cref="IAstStage"/>),
/// and a stage handed none works its tree over whole.
/// </para>
/// </summary>
/// <param name="Before">The tree this one was made from a change to.</param>
/// <param name="Children">What changed among the root's children, in order, no two reaching the same child.</param>
public sealed record SyntaxChange(ContentNode Before, IReadOnlyList<ChildChange> Children)
{
    /// <summary>The same change, told of what <paramref name="before"/> became — the tree a stage made last, for the tree it makes now.</summary>
    public SyntaxChange From(ContentNode before) => this with { Before = before };

    /// <summary>
    /// Where the child standing at <paramref name="now"/> among a node's children stood before <paramref name="changes"/> — the node's
    /// changes — or -1 where a run made again holds it.
    /// </summary>
    public static int Was(IReadOnlyList<ChildChange> changes, int now)
    {
        var grown = 0;
        for (var at = 0; at < changes.Count; at++)
        {
            var change = changes[at];
            if (now < change.At) break;
            if (now < change.At + change.Inserted) return change.Within is null ? -1 : now - grown;

            grown += change.Inserted - change.Removed;
        }

        return now - grown;
    }

    /// <summary>
    /// Where the child that stood at <paramref name="was"/> among a node's children before <paramref name="changes"/> — the node's changes —
    /// stands now, or -1 where a run the changes made again took its place.
    /// </summary>
    public static int Standing(IReadOnlyList<ChildChange> changes, int was)
    {
        var grown = 0;
        for (var at = 0; at < changes.Count; at++)
        {
            var start = changes[at].At - grown;
            if (was < start) break;
            if (was < start + changes[at].Removed) return -1;

            grown += changes[at].Inserted - changes[at].Removed;
        }

        return was + grown;
    }

    /// <summary>
    /// The change, if any, that reaches the child standing at <paramref name="now"/> among a node's children: a run made again holding it,
    /// or a change within it.
    /// </summary>
    public static ChildChange? At(IReadOnlyList<ChildChange> changes, int now)
    {
        for (var at = 0; at < changes.Count; at++)
        {
            var change = changes[at];
            if (now < change.At) break;
            if (now < change.At + change.Inserted) return change;
        }

        return null;
    }

    /// <summary>
    /// The child of a node's children before <paramref name="changes"/> that the child standing at <paramref name="at"/> now stands for — the
    /// very node, one moved along, or one changed only within, what changed in it then said by <paramref name="within"/> — or null where a run
    /// made again holds it, and it stands for nothing that was.
    /// </summary>
    public static ContentNode? Stood(IReadOnlyList<ChildChange> changes, IReadOnlyList<ContentNode> was, int at, out IReadOnlyList<ChildChange>? within)
    {
        within = At(changes, at)?.Within;
        var stood = Was(changes, at);
        return stood < 0 ? null : was[stood];
    }

    /// <summary>
    /// What a walk that keeps each child where it stood makes of a node's children <paramref name="now"/>, told <paramref name="changes"/> among
    /// them since they were <paramref name="was"/>, of which it made <paramref name="made"/>: a child that is the very one that stood there before
    /// is what was made of that one, and every other is made by <paramref name="child"/> — handed, for one standing for a child that was, that child
    /// and what was made of it, and what changed within it where only that did. Null where <paramref name="child"/> cannot make one, or the walk
    /// did not keep the children where they stood.
    ///
    /// <para>
    /// What is made is <paramref name="made"/> with what <paramref name="child"/> made put in the places it made it for, so every run of it holding
    /// none of them is shared, not copied (<see cref="ContentList{T}"/>). The children no change names are told apart from the ones that stood there
    /// a run at a time: where <paramref name="now"/> holds the very run <paramref name="was"/> did, nothing in it is looked at — so following a change
    /// to one of a hundred thousand children reaches that child and the runs over it, whoever made the children now.
    /// </para>
    /// </summary>
    public static ContentList<ContentNode>? Followed(ContentList<ContentNode> now, ContentList<ContentNode> was, ContentList<ContentNode> made,
                                                     IReadOnlyList<ChildChange> changes, ChildFollowing child)
    {
        if (made.Count != was.Count) return null;

        // What the walk makes again, in the order the children stand: one child in place of the one that stood where it stands, or a run of them
        // in place of the run a change made again.
        var remade = new List<(int Was, int Removed, ContentNode? One, ContentNode[]? Run)>();
        var (from, grown) = (0, 0);

        // Whether every child made again is the very child it was handed — which, for a walk that handed on the very children it was handed before,
        // makes what it hands on now the very children it is handed: nothing to put anywhere.
        var handedOn = ReferenceEquals(made, was) || made.HoldsTheSameAs(was);

        bool Kept(int until)
        {
            var by = -grown;
            return now.Differing(was, from, until - from, by, at =>
                child(at, now[at], was[at + by], made[at + by], null) is { } one && Add(at + by, one, now[at]));
        }

        bool Add(int stood, ContentNode one, ContentNode handed)
        {
            handedOn &= ReferenceEquals(one, handed);
            remade.Add((stood, 1, one, null));
            return true;
        }

        foreach (var change in changes)
        {
            if (!Kept(change.At)) return null;

            if (change.Within is { } within)
            {
                var stood = change.At - grown;
                if (child(change.At, now[change.At], was[stood], made[stood], within) is not { } one) return null;
                Add(stood, one, now[change.At]);
            }
            else
            {
                var run = new ContentNode[change.Inserted];
                for (var at = 0; at < run.Length; at++)
                    if (child(change.At + at, now[change.At + at], null, null, null) is { } one)
                    {
                        run[at] = one;
                        handedOn &= ReferenceEquals(one, now[change.At + at]);
                    }
                    else return null;

                remade.Add((change.At - grown, change.Removed, null, run));
            }

            from = change.At + change.Inserted;
            grown += change.Inserted - change.Removed;
        }

        if (!Kept(now.Count)) return null;

        return handedOn ? now : Put(made, remade);
    }

    /// <summary>
    /// <paramref name="made"/> with <paramref name="remade"/> put in it, each in place of what stood where it says — from the last, so where each
    /// says is where it is. Put one by one, every run none reaches is shared; where they reach so much of a long list that copying it is cheaper,
    /// it is copied once and they are written into the copy.
    /// </summary>
    private static ContentList<ContentNode> Put(ContentList<ContentNode> made, List<(int Was, int Removed, ContentNode? One, ContentNode[]? Run)> remade)
    {
        if (remade.Count == 0) return made;

        if (made.Count > ContentRuns.RunLength && remade.Count > made.Count / ContentRuns.RunLength)
        {
            var all = new List<ContentNode>(made.Count);
            var at = 0;
            foreach (var (stood, removed, one, run) in remade)
            {
                for (; at < stood; at++) all.Add(made[at]);
                if (one is not null) all.Add(one);
                else all.AddRange(run!);
                at = stood + removed;
            }

            for (; at < made.Count; at++) all.Add(made[at]);
            return all;
        }

        for (var last = remade.Count - 1; last >= 0; last--)
        {
            var (stood, removed, one, run) = remade[last];
            // One child in place of one — what re-reading a block makes — is put in place, which copies only the path down to it.
            made = one is not null ? made.With(stood, one)
                 : removed == 1 && run!.Length == 1 ? made.With(stood, run[0])
                 : made.Spliced(stood, removed, run);
        }

        return made;
    }

    /// <summary>
    /// <paramref name="node"/> holding <paramref name="children"/> — the node itself where they are the very children it holds, told a run at a time
    /// where the two lists share runs.
    /// </summary>
    public static ContentNode Remade(ContentNode node, ContentList<ContentNode> children) =>
        node.Children.HoldsTheSameAs(children) ? node : node.With(children);
}

/// <summary>
/// A run of a node's children made again, or one child changed within: <see cref="Removed"/> children standing at <see cref="At"/> before
/// replaced by the <see cref="Inserted"/> standing there now — or, where <see cref="Within"/> says what changed inside it, the one child
/// at <see cref="At"/> standing for the child that stood there, changed only as that says.
/// </summary>
/// <param name="At">Where the run starts among the node's children now.</param>
/// <param name="Removed">How many children it replaced.</param>
/// <param name="Inserted">How many it holds now.</param>
/// <param name="Within">What changed among the one child's own children, where that is all that changed in it — then one replaces one.</param>
/// <param name="Kind">
/// What the change is, in the words of the language whose tree it is — characters written inside a run, a row put in — read only by that
/// language's own stages and builder, which know what it means; null where it says no more than which children were made again.
/// </param>
public readonly record struct ChildChange(int At, int Removed, int Inserted, IReadOnlyList<ChildChange>? Within = null, object? Kind = null)
{
    /// <summary>The child at <paramref name="at"/>, changed only as <paramref name="within"/> says among its own children.</summary>
    public static ChildChange Inside(int at, IReadOnlyList<ChildChange> within, object? kind = null) => new(at, 1, 1, within, kind);

    /// <summary><paramref name="removed"/> children at <paramref name="at"/> replaced by <paramref name="inserted"/> made again.</summary>
    public static ChildChange Spliced(int at, int removed, int inserted, object? kind = null) => new(at, removed, inserted, null, kind);
}

/// <summary>
/// What a walk makes of the child standing at <paramref name="at"/>, <paramref name="now"/> — handed the child it stands for in what was,
/// <paramref name="was"/>, and what was made of that, <paramref name="made"/>, where it stands for one, and what changed within it where only
/// that did — or null where it cannot make it.
/// </summary>
public delegate ContentNode? ChildFollowing(int at, ContentNode now, ContentNode? was, ContentNode? made, IReadOnlyList<ChildChange>? within);

/// <summary>What a stage made of a tree, and what it changed to make it from what it made before — null where it cannot say.</summary>
public readonly record struct StagedTree(ContentNode Tree, SyntaxChange? Change);
