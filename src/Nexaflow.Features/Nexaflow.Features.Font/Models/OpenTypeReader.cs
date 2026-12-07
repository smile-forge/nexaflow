namespace Nexaflow.Features.Font.Models;

/// <summary>
/// Reads the faces of an OpenType or TrueType font file from its bytes: a single sfnt (<c>.ttf</c>, <c>.otf</c>) or a TrueType
/// collection (<c>.ttc</c>), whose faces share tables. Only the table directory is read here; each <see cref="FontFace"/> reads
/// what it says about itself from its own tables. No UI toolkit is involved — this says what the file declares, and leaves
/// drawing it to whoever draws.
/// </summary>
public static class OpenTypeReader
{
    /// <summary>Every face in <paramref name="data"/>, in the file's order. Throws <see cref="InvalidDataException"/> for bytes
    /// that are no font.</summary>
    /// <param name="data">The whole file — kept by the faces, which hand it, or their part of it, to whoever draws them.</param>
    /// <param name="filePath">Where the file is, for the faces to say; null when it is not a file of its own.</param>
    public static IReadOnlyList<FontFace> ReadFaces(byte[] data, string? filePath = null)
    {
        if (data.Length < 12) throw new InvalidDataException("Too short to be a font file.");

        var tag = SfntBytes.U32(data, 0);
        if (tag == SfntTags.CollectionTag)
        {
            var count = SfntBytes.U32(data, 8);
            if (count == 0 || 12 + (long)count * 4 > data.Length) throw new InvalidDataException("Not a font collection: its header is broken.");

            var faces = new List<FontFace>((int)count);
            for (var i = 0; i < count; i++)
                faces.Add(ReadFace(data, checked((int)SfntBytes.U32(data, 12 + i * 4)), i, inCollection: true, filePath));
            return faces;
        }

        if (!SfntTags.IsFontFlavor(tag)) throw new InvalidDataException("Not an OpenType or TrueType font.");
        return [ReadFace(data, 0, 0, inCollection: false, filePath)];
    }

    private static FontFace ReadFace(byte[] data, int offset, int index, bool inCollection, string? filePath)
    {
        if (offset < 0 || offset + 12 > data.Length) throw new InvalidDataException("A face of the collection lies outside the file.");

        var flavor = SfntBytes.U32(data, offset);
        if (!SfntTags.IsFontFlavor(flavor)) throw new InvalidDataException("Not an OpenType or TrueType font.");

        int count = SfntBytes.U16(data, offset + 4);
        if (offset + 12 + count * 16 > data.Length) throw new InvalidDataException("The font's table directory runs past the end of the file.");

        var tables = new Dictionary<uint, SfntTable>(count);
        for (var i = 0; i < count; i++)
        {
            var record = offset + 12 + i * 16;
            var tableOffset = SfntBytes.U32(data, record + 8);
            var length = SfntBytes.U32(data, record + 12);
            if (tableOffset + (long)length > data.Length) continue;   // a table past the end is as good as absent
            var tableTag = SfntBytes.U32(data, record);
            tables[tableTag] = new SfntTable(tableTag, SfntBytes.U32(data, record + 4), (int)tableOffset, (int)length);
        }

        if (!tables.ContainsKey(SfntTags.Cmap) && !tables.ContainsKey(SfntTags.Name))
            throw new InvalidDataException("The font has neither a character map nor names.");

        return new FontFace(data, flavor, tables, index, inCollection, filePath);
    }
}

/// <summary>The four-byte tags this feature reads by.</summary>
internal static class SfntTags
{
    public const uint CollectionTag  = 0x74746366; // 'ttcf'
    public const uint TrueTypeFlavor = 0x00010000;
    public const uint CffFlavor      = 0x4F54544F; // 'OTTO'
    public const uint AppleTrueType  = 0x74727565; // 'true'

    public const uint Cmap = 0x636D6170;
    public const uint Head = 0x68656164;
    public const uint Hhea = 0x68686561;
    public const uint Maxp = 0x6D617870;
    public const uint Name = 0x6E616D65;
    public const uint Os2  = 0x4F532F32;
    public const uint Post = 0x706F7374;
    public const uint Cff  = 0x43464620;
    public const uint Cff2 = 0x43464632;

    public static bool IsFontFlavor(uint tag) => tag is TrueTypeFlavor or CffFlavor or AppleTrueType;
}

/// <summary>Big-endian reads, as every sfnt field is stored.</summary>
internal static class SfntBytes
{
    public static int U16(ReadOnlySpan<byte> b, int at) => (b[at] << 8) | b[at + 1];

    public static short I16(ReadOnlySpan<byte> b, int at) => (short)U16(b, at);

    public static uint U32(ReadOnlySpan<byte> b, int at) =>
        ((uint)b[at] << 24) | ((uint)b[at + 1] << 16) | ((uint)b[at + 2] << 8) | b[at + 3];

    public static int I32(ReadOnlySpan<byte> b, int at) => (int)U32(b, at);
}
