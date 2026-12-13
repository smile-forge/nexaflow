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
    /// </summary>
    public static ContentNode[]? Followed(IReadOnlyList<ContentNode> now, IReadOnlyList<ContentNode> was, IReadOnlyList<ContentNode> made,
                                          IReadOnlyList<ChildChange> changes, ChildFollowing child)
    {
        if (made.Count != was.Count) return null;

        var followed = new ContentNode[now.Count];
        var (next, grown) = (0, 0);

        // The children and the changes walked together: each change passed once, as the children reach it.
        for (var at = 0; at < now.Count; at++)
        {
            while (next < changes.Count && at >= changes[next].At + changes[next].Inserted)
            {
                grown += changes[next].Inserted - changes[next].Removed;
                next++;
            }

            var reached = next < changes.Count && at >= changes[next].At ? changes[next] : (ChildChange?)null;
            var stood = reached is { Within: null } ? -1 : at - grown;
            var within = reached?.Within;

            if (stood >= 0 && within is null && ReferenceEquals(now[at], was[stood]))
            {
                followed[at] = made[stood];
                continue;
            }

            if ((stood < 0 ? child(at, now[at], null, null, null) : child(at, now[at], was[stood], made[stood], within)) is not { } one) return null;
            followed[at] = one;
        }

        return followed;
    }

    /// <summary><paramref name="node"/> holding <paramref name="children"/> — the node itself where they are the very children it holds.</summary>
    public static ContentNode Remade(ContentNode node, ContentNode[] children)
    {
        var held = node.Children;
        if (held.Count == children.Length)
        {
            var same = true;
            for (var at = 0; at < children.Length && same; at++) same = ReferenceEquals(held[at], children[at]);
            if (same) return node;
        }

        return node.With(children);
    }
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
