namespace Nexaflow.Fonts;

/// <summary>
/// One face of a font file: its flavour, where each of its tables sits in the file, and its place in a collection. Its tables are read
/// from the file it was found in, which it keeps.
/// </summary>
public sealed class SfntFace
{
    internal SfntFace(byte[] file, uint flavor, IReadOnlyDictionary<uint, SfntTable> tables, int index, bool inCollection)
    {
        File = file;
        Flavor = flavor;
        Tables = tables;
        Index = index;
        InCollection = inCollection;
    }

    /// <summary>The whole file the face was read from.</summary>
    public byte[] File { get; }

    /// <summary>What its outlines are: <see cref="SfntTags.TrueTypeFlavor"/>, <see cref="SfntTags.CffFlavor"/> or <see cref="SfntTags.AppleTrueType"/>.</summary>
    public uint Flavor { get; }

    /// <summary>Each of its tables by tag.</summary>
    public IReadOnlyDictionary<uint, SfntTable> Tables { get; }

    /// <summary>Its place in its file: in a collection, its index there; otherwise nought.</summary>
    public int Index { get; }

    /// <summary>Whether the file is a collection of faces.</summary>
    public bool InCollection { get; }

    /// <summary>The bytes of the table <paramref name="tag"/>; empty where the face has none.</summary>
    public ReadOnlySpan<byte> Table(uint tag) => Tables.TryGetValue(tag, out var table) ? File.AsSpan(table.Offset, table.Length) : default;

    /// <summary>The bytes of the table <paramref name="tag"/>, to be held; empty where the face has none.</summary>
    public ReadOnlyMemory<byte> TableMemory(uint tag) => Tables.TryGetValue(tag, out var table) ? File.AsMemory(table.Offset, table.Length) : default;
}
