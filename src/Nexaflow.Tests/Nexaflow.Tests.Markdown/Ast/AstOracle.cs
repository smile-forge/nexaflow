using Nexaflow.Markdown.Ast;

namespace Nexaflow.Tests.Markdown.Ast;

/// <summary>
/// What a parser has to have said about where it read a tree from, checked without trusting the order of the tree.
///
/// <para>
/// A round-trip check alone cannot tell a piece that says where it was read from apart from one that says nothing, because
/// a tree printed in the order it was built comes out the same either way. These two checks can: <see cref="Faults"/> asks
/// every piece standing for characters where it was read from and holds the answer against the source, and
/// <see cref="Reversed"/> puts the parts of every piece in the opposite order, which only still prints as the source if
/// every piece of it knows its own place. Together they are what makes an offset provable rather than plausible.
/// </para>
/// </summary>
internal static class AstOracle
{
    /// <summary>
    /// The same tree with the parts of every piece in the opposite order — the sharpest statement of a stage being free to
    /// hand back the pieces it was given in any order it likes. An origin saying no offset follows the piece before it by
    /// definition (<see cref="ContentNode.IsOrigin"/>), so it is first given the place following comes to, and only then moved.
    /// </summary>
    public static ContentNode Reversed(ContentNode node) => Reverse(Pinned(node, node.Offset ?? 0, 0));

    private static ContentNode Reverse(ContentNode node) =>
        node.Children.Count == 0 ? node : node.With([.. node.Children.Select(Reverse).Reverse()]);

    /// <summary>
    /// <paramref name="node"/>, standing at <paramref name="stands"/> and counting from <paramref name="shift"/>, with every origin in it that says
    /// no offset saying the one it stands at, counted from the origin holding it.
    /// </summary>
    private static ContentNode Pinned(ContentNode node, int stands, int shift)
    {
        if (node.Children.Count == 0) return node;

        var frame = node.IsOrigin ? stands : shift;
        var pinned = new List<ContentNode>(node.Children.Count);

        foreach (var (child, start, counted) in node.PartsPlaced(stands, shift))
        {
            var made = Pinned(child, start, counted);
            pinned.Add(child.IsOrigin && child.Offset is null ? made.With(made.Children, start - frame) : made);
        }

        return node.With(pinned);
    }

    /// <summary>
    /// What is wrong with where <paramref name="tree"/> says its pieces were read from in <paramref name="source"/>, which is
    /// nothing for a tree a parser has said all of it about.
    ///
    /// <para>
    /// Every piece standing for characters has to say where it was read from, because a piece standing for characters is the
    /// only thing that stands for any. A piece made of parts may say, and is held to it where it does; one that does not is a
    /// stage grouping what it was handed, which reads no source and so has nothing to say about it — or an origin following the
    /// piece before it, which is held to where that puts it. Every place is counted through the origins it stands in.
    /// </para>
    /// <para>
    /// Nothing under a derived piece is asked, for the same reason nothing under one is printed: a stage may hang whatever
    /// explains something there, and none of it stands for characters anybody wrote.
    /// </para>
    /// </summary>
    public static IEnumerable<string> Faults(string source, ContentNode tree) => Faults(source, tree, tree.Offset ?? 0, 0);

    /// <summary>What is wrong with where <paramref name="tree"/>, standing at <paramref name="stands"/> and counting from <paramref name="shift"/>, says it was read from.</summary>
    private static IEnumerable<string> Faults(string source, ContentNode tree, int stands, int shift)
    {
        if (tree.IsDerived) yield break;

        if (tree.Offset is null && !tree.IsOrigin)
        {
            if (tree.IsLeaf && tree.Width > 0) yield return $"{Named(tree)} does not say where it was read from";
        }
        else if (stands < 0 || stands + tree.Width > source.Length)
        {
            yield return $"{Named(tree)} claims {stands}+{tree.Width} of {source.Length}";
        }
        else if (source.Substring(stands, tree.Width) is var said && !string.Equals(said, tree.Print(), StringComparison.Ordinal))
        {
            yield return $"{Named(tree)} at {stands} prints {Shortened(tree.Print())} where the source says {Shortened(said)}";
        }

        foreach (var (child, start, counted) in tree.PartsPlaced(stands, shift))
            foreach (var fault in Faults(source, child, start, counted))
                yield return fault;
    }

    /// <summary>What to call a piece in a complaint about it.</summary>
    private static string Named(ContentNode node) => $"{node.Kind}[{node.Role}]";

    /// <summary>Text short enough to read in a failure, quoted and with its line breaks shown.</summary>
    private static string Shortened(string text)
    {
        var said = text.Replace("\r", "\\r").Replace("\n", "\\n");

        return said.Length <= 40 ? $"'{said}'" : $"'{said[..40]}'...";
    }
}
