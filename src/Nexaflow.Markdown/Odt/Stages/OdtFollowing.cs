using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// What an OpenDocument's stages tell on of a change they followed. Each follows what the parser says it read again down through what holds the
/// text's blocks (<see cref="OdtReading.AboveBlocks"/>) and works each block it reached out afresh, whole — so what it tells the next stage, and the
/// builder, is the change down to the blocks, a block changed within it said to be made again.
/// </summary>
internal static class OdtFollowing
{
    /// <summary><paramref name="change"/>, told of <paramref name="made"/> — what a stage made of the tree it was made from — down to the text's blocks.</summary>
    public static SyntaxChange Told(SyntaxChange change, ContentNode made) => new(made, Cut(change.Children, 0));

    /// <summary><paramref name="changes"/> among the children of something whose children stand <paramref name="depth"/> deep, each block changed within it made again.</summary>
    private static IReadOnlyList<ChildChange> Cut(IReadOnlyList<ChildChange> changes, int depth)
    {
        var cut = new ChildChange[changes.Count];

        for (var at = 0; at < changes.Count; at++)
        {
            var change = changes[at];
            cut[at] = change.Within is not { } within ? change
                : OdtReading.AboveBlocks(depth) ? change with { Within = Cut(within, depth + 1) }
                : ChildChange.Spliced(change.At, 1, 1, change.Kind);
        }

        return cut;
    }
}
