namespace Nexaflow.Fonts;

/// <summary>
/// The faces of an OpenType or TrueType font file, read from its bytes: a single sfnt (<c>.ttf</c>, <c>.otf</c>) or a collection
/// (<c>.ttc</c>), whose faces share tables. Only the table directory is read here; what a face says of itself is in its tables.
/// </summary>
public static class SfntFile
{
    /// <summary>Every face in <paramref name="data"/>, in the file's order. Throws <see cref="InvalidDataException"/> for bytes that are no font.</summary>
    public static IReadOnlyList<SfntFace> ReadFaces(byte[] data)
    {
        if (data.Length < 12) throw new InvalidDataException("Too short to be a font file.");

        var tag = SfntBytes.U32(data, 0);
        if (tag == SfntTags.CollectionTag)
        {
            var count = SfntBytes.U32(data, 8);
            if (count == 0 || 12 + (long)count * 4 > data.Length) throw new InvalidDataException("Not a font collection: its header is broken.");

            var faces = new List<SfntFace>((int)count);
            for (var i = 0; i < count; i++)
                faces.Add(ReadFace(data, checked((int)SfntBytes.U32(data, 12 + i * 4)), i, inCollection: true));
            return faces;
        }

        if (!SfntTags.IsFontFlavor(tag)) throw new InvalidDataException("Not an OpenType or TrueType font.");
        return [ReadFace(data, 0, 0, inCollection: false)];
    }

    private static SfntFace ReadFace(byte[] data, int offset, int index, bool inCollection)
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

        return new SfntFace(data, flavor, tables, index, inCollection);
    }

    /// <summary>
    /// The tables named <paramref name="tags"/> of every face in <paramref name="file"/>, in the file's order — read from where the file's
    /// directory says they are and nothing else of it, so a face's names and style are had from a font of many megabytes without reading
    /// the rest. A face without one of them is given without it. Throws <see cref="InvalidDataException"/> for a file that is no font.
    /// </summary>
    public static IReadOnlyList<IReadOnlyDictionary<uint, byte[]>> ReadTables(Stream file, IReadOnlyCollection<uint> tags)
    {
        var header = Bytes(file, 0, 12);
        var tag = SfntBytes.U32(header, 0);

        long[] offsets;
        if (tag == SfntTags.CollectionTag)
        {
            var count = SfntBytes.U32(header, 8);
            if (count == 0 || 12 + (long)count * 4 > file.Length) throw new InvalidDataException("Not a font collection: its header is broken.");

            var listed = Bytes(file, 12, checked((int)count * 4));
            offsets = [.. Enumerable.Range(0, (int)count).Select(i => (long)SfntBytes.U32(listed, i * 4))];
        }
        else if (SfntTags.IsFontFlavor(tag)) offsets = [0];
        else throw new InvalidDataException("Not an OpenType or TrueType font.");

        var faces = new List<IReadOnlyDictionary<uint, byte[]>>(offsets.Length);
        foreach (var offset in offsets)
        {
            var face = Bytes(file, offset, 12);
            if (!SfntTags.IsFontFlavor(SfntBytes.U32(face, 0))) throw new InvalidDataException("Not an OpenType or TrueType font.");

            int count = SfntBytes.U16(face, 4);
            var directory = Bytes(file, offset + 12, count * 16);
            var tables = new Dictionary<uint, byte[]>(tags.Count);
            for (var i = 0; i < count; i++)
            {
                var record = i * 16;
                var tableTag = SfntBytes.U32(directory, record);
                var at = SfntBytes.U32(directory, record + 8);
                var length = SfntBytes.U32(directory, record + 12);
                if (!tags.Contains(tableTag) || at + (long)length > file.Length) continue;   // a table past the end is as good as absent

                tables[tableTag] = Bytes(file, at, checked((int)length));
            }
            faces.Add(tables);
        }
        return faces;
    }

    /// <summary><paramref name="count"/> bytes of <paramref name="file"/> from <paramref name="at"/>.</summary>
    private static byte[] Bytes(Stream file, long at, int count)
    {
        if (at < 0 || at + count > file.Length) throw new InvalidDataException("The font's directory runs past the end of the file.");

        file.Position = at;
        var bytes = new byte[count];
        file.ReadExactly(bytes);
        return bytes;
    }
}
