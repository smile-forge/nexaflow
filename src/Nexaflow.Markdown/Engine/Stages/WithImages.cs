using System;
using Nexaflow.Markdown.Layout;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Engine.Stages;

/// <summary>
/// The picture an <c>![alt](where)</c> names, found and hung on the image that named it.
///
/// <para>
/// A stage rather than something the builder does, because finding a picture is nobody's business but the
/// host's: where a name resolves to depends on the document — one read from a language pack brings its
/// pictures along, one on disk has a folder — and that is a fact about this showing of the block, settled
/// between reading the source and drawing it. A builder is handed a tree that already has the picture in it.
/// </para>
/// <para>
/// What it hangs is the image itself (<see cref="ContentNode.Held"/>) rather than somewhere to find one,
/// because there may be nowhere: a host can hand back an image it holds in memory and never had a path for.
/// </para>
/// <para>
/// An image nothing could be found for is left exactly as it was, and the builder draws the words the writer
/// wrote instead of it — which is what alt text is for, and the only thing to show when the picture is gone.
/// </para>
/// <para>
/// <strong>Told what changed, it works over only the pieces the change reached</strong> (<see cref="SyntaxChange"/>): every other of the
/// tree's own pieces is what it made of that piece before, so long as each picture that piece named is still the one found for its name.
/// Where any is not, the tree is worked over whole.
/// </para>
/// </summary>
/// <param name="find">What this showing of the document resolves a name against (<see cref="ContentInputs.Pictures"/>).</param>
/// <param name="memory">What it keeps of what it made, to follow a change from — none, and every tree is worked over whole.</param>
public sealed class WithImages(Func<string, LayoutPicture?>? find, StageMemory? memory = null) : IAstStage
{
    /// <summary>The role a found picture is hung under.</summary>
    public const string Picture = "picture";

    /// <inheritdoc/>
    public string Name => "markdown:images";

    /// <inheritdoc/>
    public ContentNode Run(ContentNode tree)
    {
        if (find is null) return tree;

        var asked = new List<Asked>();
        var made = new ContentNode[tree.Children.Count];

        for (var at = 0; at < made.Length; at++) made[at] = this.Piece(tree.Children[at], at, asked);

        return this.Kept(SyntaxChange.Remade(tree, made), asked);
    }

    /// <summary>
    /// The tree with its pictures hung, told <paramref name="change"/> since the one it worked over last: each of its own pieces the change
    /// reached worked over again, and every other what it made of it before, where each picture it named is still the one found.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        // With nothing to find a picture with, nothing is hung: the tree handed on is the tree handed in, and changed as it was told.
        if (find is null) return new StagedTree(tree, change);

        return memory is null
            ? new StagedTree(this.Run(tree), null)
            : memory.Staged(typeof(WithImages), tree, change, this.Run,
                            (was, made) => memory.Recalled<Pictured>(typeof(Pictured), made) is { } kept ? this.Followed(tree, was, made, change!, kept) : null);
    }

    /// <summary>The picture hung on a part, or null where nothing was found for it.</summary>
    public static LayoutPicture? Of(ContentPart? part)
    {
        if (part is null) return null;

        foreach (var child in part.Children)
            foreach (var held in child.Children)
                if (held.Node.Role == Picture && held.Node.Held is LayoutPicture picture)
                    return picture;

        return null;
    }

    /// <summary>What the stage asked for to make a tree: every picture each of the tree's own pieces named, and what was found for it.</summary>
    private sealed record Pictured(Asked[] Asked);

    /// <summary>A picture the tree's own piece <paramref name="Piece"/> named, and what was found for that name.</summary>
    private readonly record struct Asked(int Piece, string Name, LayoutPicture? Found);

    /// <summary>The names the piece being worked over asks for, where they are being kept.</summary>
    private (List<Asked> Asked, int Piece)? _asking;

    /// <summary>
    /// <paramref name="tree"/> as <paramref name="change"/> leaves it, from <paramref name="was"/>, of which this made <paramref name="made"/>
    /// asking <paramref name="kept"/> — or null where a name a piece kept named is found as something else now.
    /// </summary>
    private StagedTree? Followed(ContentNode tree, ContentNode was, ContentNode made, SyntaxChange change, Pictured kept)
    {
        var asked = new List<Asked>(kept.Asked.Length);

        foreach (var (piece, name, found) in kept.Asked)
        {
            if (SyntaxChange.Standing(change.Children, piece) is not (>= 0 and var stands)) continue;
            if (!Equals(find!(name), found)) return null;

            asked.Add(new Asked(stands, name, found));
        }

        var count = asked.Count;
        if (SyntaxChange.Followed(tree.Children, was.Children, made.Children, change.Children,
                                  (at, now, _, _, _) => this.Piece(now, at, asked)) is not { } pieces) return null;

        if (asked.Count > count) asked.Sort(static (one, other) => one.Piece.CompareTo(other.Piece));

        return new StagedTree(this.Kept(SyntaxChange.Remade(tree, pieces), asked), change.From(made));
    }

    /// <summary><paramref name="made"/>, kept with what was asked for to make it, for the next tree to follow from.</summary>
    private ContentNode Kept(ContentNode made, List<Asked> asked)
    {
        memory?.Keep(typeof(Pictured), made, new Pictured([.. asked]));
        return made;
    }

    /// <summary>The tree's own piece standing <paramref name="at"/> with its pictures hung, every name it asks for put in <paramref name="asked"/>.</summary>
    private ContentNode Piece(ContentNode piece, int at, List<Asked> asked)
    {
        _asking = (asked, at);

        try
        {
            return AstRewrite.Each(piece, this.Found);
        }
        finally
        {
            _asking = null;
        }
    }

    private ContentNode Found(ContentNode node)
    {
        if (node.Kind != MarkdownKinds.Image) return node;

        // Already answered, which is what makes running this twice the same as running it once.
        foreach (var child in node.Children)
            foreach (var held in child.Children)
                if (held.Role == Picture) return node;

        if (Said(node) is not { Length: > 0 } named) return node;

        var picture = find!(named);
        if (_asking is (var asked, var piece)) asked.Add(new Asked(piece, named, picture));

        return picture is null ? node : node.Holding(MarkdownKinds.Image, Picture, picture);
    }

    /// <summary>Where an image says it points, which is the only part of it that names a picture.</summary>
    private static string? Said(ContentNode node) => MarkdownLinks.Goes(node);
}
