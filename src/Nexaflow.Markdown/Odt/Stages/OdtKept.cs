using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// What an OpenDocument's stages and builder made of one of the document's origins — a part, a part's section, a block of its text
/// (<see cref="OdtReading"/>) — kept where the document keeps that work from one reading to the next (<see cref="StageMemory"/>): an origin
/// the parser hands back as the same object, worked over with what it was worked over with before, is what it came to before. So a keystroke
/// works over the block it was typed in, and every other block is found again.
/// </summary>
internal static class OdtKept
{
    /// <summary>
    /// What <paramref name="by"/> made of <paramref name="piece"/> where <paramref name="basis"/> — what else that turns on, compared by value — is
    /// what it was; or null where nothing was kept for it, or what was kept was made with something else.
    /// </summary>
    public static T? Recalled<T>(StageMemory? memory, Type by, ContentNode piece, object? basis) where T : class =>
        memory?.Recalled<Made>(by, piece) is { } kept && Equals(kept.Basis, basis) ? kept.What as T : null;

    /// <summary>Keeps <paramref name="made"/> as what <paramref name="by"/> made of <paramref name="piece"/> with <paramref name="basis"/>.</summary>
    public static void Keep(StageMemory? memory, Type by, ContentNode piece, object? basis, object made) =>
        memory?.Keep(by, piece, new Made(basis, made));

    /// <summary>What was made, and what else it was made with.</summary>
    private sealed record Made(object? Basis, object What);
}

/// <summary>
/// Pieces something was made from, in order, each with what it stood as — the same only where every piece is the very piece it was: what a
/// thing read from several of a document's origins, its style sheet, is kept with.
/// </summary>
internal sealed class OdtKeptPieces(IReadOnlyList<(object? As, ContentNode Piece)> pieces) : IEquatable<OdtKeptPieces>
{
    public IReadOnlyList<(object? As, ContentNode Piece)> Pieces { get; } = pieces;

    public bool Equals(OdtKeptPieces? other)
    {
        if (other is null || other.Pieces.Count != Pieces.Count) return false;

        for (var at = 0; at < Pieces.Count; at++)
            if (!ReferenceEquals(Pieces[at].Piece, other.Pieces[at].Piece) || !Equals(Pieces[at].As, other.Pieces[at].As)) return false;

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as OdtKeptPieces);

    public override int GetHashCode() => Pieces.Count;
}

/// <summary>
/// A table of entries compared by what it holds — the same where it holds the same keys, each with an equal entry: what a document's pictures
/// and changes are kept with, which are made again with every reading. The last table found the same is remembered, so laying every block of
/// a document against one compares the two tables once.
/// </summary>
internal sealed class OdtKeptEntries<T>(IReadOnlyDictionary<string, T> entries) : IEquatable<OdtKeptEntries<T>>
{
    private OdtKeptEntries<T>? _same;

    public IReadOnlyDictionary<string, T> Entries { get; } = entries;

    public bool Equals(OdtKeptEntries<T>? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(other, this) || ReferenceEquals(other, _same)) return true;
        if (other.Entries.Count != Entries.Count) return false;

        foreach (var (key, value) in Entries)
            if (!other.Entries.TryGetValue(key, out var held) || !EqualityComparer<T>.Default.Equals(value, held)) return false;

        _same = other;
        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as OdtKeptEntries<T>);

    public override int GetHashCode() => Entries.Count;
}
