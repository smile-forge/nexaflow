using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// What an OpenDocument's stages and builder made of one of the document's origins — a part, a part's section, a block of its text
/// (<see cref="OdtReading"/>) — kept where the document keeps that work from one reading to the next (<see cref="StageMemory"/>): an origin
/// the parser hands back as the same object, worked over with what it was worked over with before, is what it came to before. So a keystroke
/// works over the block it was typed in, and every other block is found again.
///
/// <para>
/// <strong>One record for each origin.</strong> What every stage and the builder made of an origin is kept together, by the piece the parser
/// read it as (<see cref="OdtElementNode.AsRead"/>): a block costs the memory one entry for all of it, and each stage finds its own work there
/// by what it is and by the very piece it was handed.
/// </para>
/// </summary>
internal static class OdtKept
{
    /// <summary>
    /// What <paramref name="by"/> made of <paramref name="piece"/> where <paramref name="basis"/> — what else that turns on, compared by value — is
    /// what it was; or null where nothing was kept for it, or what was kept was made of another piece or with something else.
    /// </summary>
    public static T? Recalled<T>(StageMemory? memory, Type by, ContentNode piece, object? basis) where T : class =>
        memory?.Recalled<OdtKeptWork>(typeof(OdtKept), AsRead(piece)) is { } work && work.By(by) is { } made
        && ReferenceEquals(made.From, piece) && Equals(made.Basis, basis)
            ? made.What as T
            : null;

    /// <summary>Keeps <paramref name="made"/> as what <paramref name="by"/> made of <paramref name="piece"/> with <paramref name="basis"/>.</summary>
    public static void Keep(StageMemory? memory, Type by, ContentNode piece, object? basis, object made)
    {
        if (memory is null) return;

        var read = AsRead(piece);
        if (memory.Recalled<OdtKeptWork>(typeof(OdtKept), read) is not { } work) memory.Keep(typeof(OdtKept), read, work = new OdtKeptWork());

        work.Keep(by, new OdtKeptMade(piece, basis, made));
    }

    /// <summary>What <paramref name="by"/> made of <paramref name="piece"/> last, with what that turned on — or null where nothing was kept of that very piece.</summary>
    public static OdtKeptMade? Last(StageMemory? memory, Type by, ContentNode piece) =>
        memory?.Recalled<OdtKeptWork>(typeof(OdtKept), AsRead(piece)) is { } work && work.By(by) is { } made && ReferenceEquals(made.From, piece) ? made : null;

    /// <summary>The piece <paramref name="piece"/> was read as: what everything made of it is kept by.</summary>
    private static ContentNode AsRead(ContentNode piece) => piece is OdtElementNode element ? element.AsRead : piece;
}

/// <summary>What one stage or the builder made of an origin: the piece it was handed, what else it turned on, and what it made.</summary>
internal sealed record OdtKeptMade(ContentNode From, object? Basis, object What);

/// <summary>What every stage and the builder made of one origin of the document, each by what made it.</summary>
internal sealed class OdtKeptWork
{
    private (Type By, OdtKeptMade Made)[] _made = new (Type, OdtKeptMade)[8];
    private int _count;

    /// <summary>What <paramref name="by"/> made last, or null where it made nothing yet.</summary>
    public OdtKeptMade? By(Type by)
    {
        for (var at = 0; at < _count; at++)
            if (_made[at].By == by) return _made[at].Made;

        return null;
    }

    /// <summary>Keeps <paramref name="made"/> as what <paramref name="by"/> made, in the place of what it made before.</summary>
    public void Keep(Type by, OdtKeptMade made)
    {
        for (var at = 0; at < _count; at++)
            if (_made[at].By == by)
            {
                _made[at] = (by, made);
                return;
            }

        if (_count == _made.Length) Array.Resize(ref _made, _count * 2);
        _made[_count++] = (by, made);
    }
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
