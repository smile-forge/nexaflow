using System.Buffers.Binary;

namespace Nexaflow.Features.Images.Editing.Metadata;

/// <summary>
/// A TIFF's XMP packet, which its first directory points at with tag 700. It is replaced as other TIFF tools replace it without
/// rewriting the picture: the new packet is added at the end of the file and the directory's entry pointed at it — or, where the
/// directory has no such entry, a copy of the directory with one is added there and the file's header pointed at that. The
/// picture's data, and everything else the file holds, stays where it was. BigTIFF has no place for this, and is left alone.
/// </summary>
internal static class TiffXmp
{
    public const ushort XmpTag = 700;

    private const ushort TypeByte = 1;

    /// <summary>Where the packet is: its length, and where in the file it starts.</summary>
    public readonly record struct XmpEntry(uint Count, uint Offset);

    /// <summary>The first directory's XMP entry, read by seeking; null where there is none, or this is no classic TIFF.</summary>
    public static XmpEntry? Entry(Stream file)
    {
        Span<byte> header = stackalloc byte[8];
        file.Position = 0;
        file.ReadExactly(header);
        bool bigEndian = header[0] == (byte)'M';
        if (U16(header[2..], bigEndian) != 42) return null;
        file.Position = U32(header[4..], bigEndian);

        Span<byte> count = stackalloc byte[2];
        file.ReadExactly(count);
        Span<byte> entry = stackalloc byte[12];
        for (int i = U16(count, bigEndian); i > 0; i--)
        {
            file.ReadExactly(entry);
            if (U16(entry, bigEndian) != XmpTag) continue;
            return new XmpEntry(U32(entry[4..], bigEndian), U32(entry[8..], bigEndian));
        }
        return null;
    }

    /// <summary><paramref name="file"/> with <paramref name="packet"/> as its XMP, added at its end; null where it is no classic TIFF.</summary>
    public static byte[]? WithPacket(byte[] file, byte[] packet)
    {
        if (TiffReader.Open(file) is not { } reader) return null;
        bool bigEndian = reader.BigEndian;
        uint first = reader.FirstDirectoryOffset;

        var fields = reader.Fields(first).ToList();
        int packetAt = Even(file.Length);
        int tail = Even(packetAt + packet.Length);
        bool hasEntry = fields.Any(f => f.Tag == XmpTag);

        // A directory of its own, with the entry added in its place among the others, after the packet.
        int directoryLength = hasEntry ? 0 : 2 + (fields.Count + 1) * 12 + 4;
        var output = new byte[tail + directoryLength];
        file.CopyTo(output, 0);
        packet.CopyTo(output, packetAt);

        if (hasEntry)
        {
            int entryAt = fields.First(f => f.Tag == XmpTag).FieldAt - 8;
            WriteU16(output.AsSpan(entryAt + 2), TypeByte, bigEndian);
            WriteU32(output.AsSpan(entryAt + 4), (uint)packet.Length, bigEndian);
            WriteU32(output.AsSpan(entryAt + 8), (uint)packetAt, bigEndian);
            return output;
        }

        var directory = output.AsSpan(tail);
        WriteU16(directory, (ushort)(fields.Count + 1), bigEndian);
        int at = 2;
        bool placed = false;
        foreach (var field in fields)
        {
            if (!placed && field.Tag > XmpTag)
            {
                WriteEntry(directory[at..], packet.Length, packetAt, bigEndian);
                at += 12;
                placed = true;
            }
            file.AsSpan(field.FieldAt - 8, 12).CopyTo(directory[at..]);
            at += 12;
        }
        if (!placed)
        {
            WriteEntry(directory[at..], packet.Length, packetAt, bigEndian);
            at += 12;
        }
        file.AsSpan(reader.NextLinkAt(first), 4).CopyTo(directory[at..]);   // the next directory, as the first one linked it
        WriteU32(output.AsSpan(4), (uint)tail, bigEndian);
        return output;
    }

    private static void WriteEntry(Span<byte> entry, int count, int offset, bool bigEndian)
    {
        WriteU16(entry, XmpTag, bigEndian);
        WriteU16(entry[2..], TypeByte, bigEndian);
        WriteU32(entry[4..], (uint)count, bigEndian);
        WriteU32(entry[8..], (uint)offset, bigEndian);
    }

    private static int Even(int at) => (at + 1) & ~1;

    private static ushort U16(ReadOnlySpan<byte> at, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(at) : BinaryPrimitives.ReadUInt16LittleEndian(at);

    private static uint U32(ReadOnlySpan<byte> at, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(at) : BinaryPrimitives.ReadUInt32LittleEndian(at);

    private static void WriteU16(Span<byte> at, ushort value, bool bigEndian)
    {
        if (bigEndian) BinaryPrimitives.WriteUInt16BigEndian(at, value);
        else BinaryPrimitives.WriteUInt16LittleEndian(at, value);
    }

    private static void WriteU32(Span<byte> at, uint value, bool bigEndian)
    {
        if (bigEndian) BinaryPrimitives.WriteUInt32BigEndian(at, value);
        else BinaryPrimitives.WriteUInt32LittleEndian(at, value);
    }
}
