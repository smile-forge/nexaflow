using System.Buffers.Binary;

namespace Nexaflow.Features.Font.Models;

/// <summary>
/// Lays tables out as a font file of their own: the offset table, the directory sorted by tag, then each table 4-byte aligned.
/// How a face of a collection becomes a font a renderer can load alone, and how a decoded web font is put back together.
/// Checksums are carried over as the source gave them.
/// </summary>
internal static class SfntWriter
{
    /// <summary>One table: its tag, the checksum it was given, and its bytes.</summary>
    public readonly record struct Entry(uint Tag, uint Checksum, ReadOnlyMemory<byte> Data);

    public static byte[] Build(uint flavor, IReadOnlyList<Entry> tables)
    {
        var sorted = tables.OrderBy(t => t.Tag).ToList();
        var count = sorted.Count;
        var total = 12 + count * 16;
        var offsets = new int[count];
        for (var i = 0; i < count; i++)
        {
            offsets[i] = total;
            total += Align4(sorted[i].Data.Length);
        }

        var sfnt = new byte[total];
        var span = sfnt.AsSpan();
        var highest = HighestPowerOfTwo(count);
        BinaryPrimitives.WriteUInt32BigEndian(span, flavor);
        BinaryPrimitives.WriteUInt16BigEndian(span[4..], (ushort)count);
        BinaryPrimitives.WriteUInt16BigEndian(span[6..], (ushort)(highest * 16));
        BinaryPrimitives.WriteUInt16BigEndian(span[8..], (ushort)Log2(highest));
        BinaryPrimitives.WriteUInt16BigEndian(span[10..], (ushort)(count * 16 - highest * 16));

        for (var i = 0; i < count; i++)
        {
            var record = span[(12 + i * 16)..];
            BinaryPrimitives.WriteUInt32BigEndian(record, sorted[i].Tag);
            BinaryPrimitives.WriteUInt32BigEndian(record[4..], sorted[i].Checksum);
            BinaryPrimitives.WriteUInt32BigEndian(record[8..], (uint)offsets[i]);
            BinaryPrimitives.WriteUInt32BigEndian(record[12..], (uint)sorted[i].Data.Length);
            sorted[i].Data.Span.CopyTo(span[offsets[i]..]);
        }
        return sfnt;
    }

    private static int Align4(int n) => (n + 3) & ~3;

    private static int HighestPowerOfTwo(int n)
    {
        var p = 1;
        while (p * 2 <= n) p *= 2;
        return p;
    }

    private static int Log2(int n)
    {
        var r = 0;
        while (n > 1) { n >>= 1; r++; }
        return r;
    }
}
