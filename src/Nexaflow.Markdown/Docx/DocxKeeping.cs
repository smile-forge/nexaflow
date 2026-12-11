using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// What a docx stage made of a whole part, kept where the document keeps its stages' work (<see cref="StageMemory"/>): a part the parser
/// hands back as the same object — every part but the one a change was written in — worked over with what it was worked over with before
/// is what it came to before, so a header, the notes, the styles are worked over once, not on every keystroke in the body.
/// </summary>
internal static class DocxKeeping
{
    /// <summary>
    /// What <paramref name="stage"/> makes of <paramref name="part"/> — kept, and found again for the same part where
    /// <paramref name="basis"/>, what else it turns on compared by value, is what it was; made by <paramref name="make"/> otherwise, and kept
    /// where <paramref name="keeps"/> says what was made may be.
    /// </summary>
    public static ContentNode Part(StageMemory? memory, Type stage, ContentNode part, object? basis, Func<ContentNode> make, Func<bool>? keeps = null)
    {
        if (memory is null) return make();

        if (memory.Recalled<PartAs>(stage, part) is { } kept && Equals(kept.Basis, basis)) return kept.Made;

        var made = make();
        if (keeps?.Invoke() ?? true) memory.Keep(stage, part, new PartAs(basis, made));
        return made;
    }

    /// <summary>A part as a stage made it, and what else it was made with.</summary>
    private sealed record PartAs(object? Basis, ContentNode Made);
}

/// <summary>Entries compared by value, in order — what a stage turns on that is a table of things, as a basis it is kept with.</summary>
internal sealed record DocxKeptEntries(IReadOnlyList<KeyValuePair<string, object?>> Entries)
{
    public bool Equals(DocxKeptEntries? other) =>
        other is not null && Entries.Count == other.Entries.Count
        && Entries.Zip(other.Entries).All(pair => pair.First.Key == pair.Second.Key && Equals(pair.First.Value, pair.Second.Value));

    public override int GetHashCode() => Entries.Count;

    /// <summary><paramref name="entries"/> in the order their keys sort, ordinal.</summary>
    public static DocxKeptEntries Of(IEnumerable<KeyValuePair<string, object?>> entries) =>
        new([.. entries.OrderBy(entry => entry.Key, StringComparer.Ordinal)]);
}
