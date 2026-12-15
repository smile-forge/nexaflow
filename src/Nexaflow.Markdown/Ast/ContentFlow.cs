namespace Nexaflow.Markdown.Ast;

/// <summary>
/// What a run of pieces, printed one after another, comes to: how many characters they print as, and — where any of them says where it begins
/// (<see cref="ContentNode.Offset"/>) — where the last of those that does, and everything printed after it, ends; and whether moving the reading
/// along moves any of them (<see cref="ContentNode.Moves"/>). Worked out once for each run of a long list of children (<see cref="ContentRuns.Kept"/>),
/// so the width of a piece holding a hundred thousand, where any one of them begins, and which of them a move reaches are asked of the few runs
/// the question reaches.
/// </summary>
/// <param name="Width">How many characters the pieces print as.</param>
/// <param name="Anchored">
/// Where, counted as the pieces' offsets are, the last piece saying an offset of its own and every piece after it end — null where none says one,
/// and the run ends its width on from wherever it began.
/// </param>
/// <param name="Moves">Whether moving the reading along makes any of them again.</param>
internal readonly record struct ContentFlow(int Width, int? Anchored, bool Moves) : IContentRunKeeping<ContentNode, ContentFlow>
{
    public static ContentFlow Of(ReadOnlySpan<ContentNode> parts)
    {
        var (width, anchored, moves) = (0, (int?)null, false);
        foreach (var part in parts)
        {
            width += part.Width;
            anchored = part.Offset is { } begins ? begins + part.Width : anchored + part.Width;
            moves |= part.Moves;
        }

        return new(width, anchored, moves);
    }

    public static ContentFlow Joined(ContentFlow before, ContentFlow after) =>
        new(before.Width + after.Width, after.Anchored ?? before.Anchored + after.Width, before.Moves || after.Moves);

    /// <summary>Where what was printed before ends, for pieces counting their offsets on from <paramref name="shift"/> and printed from <paramref name="start"/>.</summary>
    public int EndsFrom(int start, int shift) => this.Anchored is { } anchored ? anchored + shift : start + this.Width;
}
