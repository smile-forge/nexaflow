using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using Nexaflow.Features.Font.Models;

namespace Nexaflow.Features.Font.Decoding;

/// <summary>
/// Decodes a WOFF 1.0 container into raw sfnt bytes. WOFF is a thin wrapper over a normal
/// TrueType/OpenType font: a 44-byte header, a table directory, then each table's data stored either
/// verbatim or zlib-compressed. Reconstruction is mechanical — inflate any compressed table and lay the
/// tables back out behind a standard sfnt offset table + directory (<see cref="SfntWriter"/>). Original table
/// checksums are preserved; no renderer validates <c>head.checkSumAdjustment</c>, so it is left as-is.
/// <para>WOFF2 (Brotli + glyf/loca transforms) is a separate, harder format — a future
/// <c>Woff2Decoder : IFontFormatDecoder</c> slots into <see cref="FontFileReader"/> alongside this.</para>
/// </summary>
public sealed class WoffDecoder : IFontFormatDecoder
{
    private const uint WoffSignature = 0x774F4646; // 'wOFF'

    public bool CanDecode(string extension) =>
        string.Equals(extension, ".woff", StringComparison.OrdinalIgnoreCase);

    public byte[] DecodeToSfnt(Stream input)
    {
        using var ms = new MemoryStream();
        input.CopyTo(ms);
        var woff = ms.ToArray();

        if (woff.Length < 44 || ReadU32(woff, 0) != WoffSignature)
            throw new InvalidDataException("Not a WOFF file (bad signature).");

        uint flavor    = ReadU32(woff, 4);
        int  numTables = ReadU16(woff, 12);

        // Read the table directory (each entry: tag, offset, compLength, origLength, origChecksum).
        var entries = new WoffEntry[numTables];
        int dir = 44;
        for (int i = 0; i < numTables; i++)
        {
            int p = dir + i * 20;
            entries[i] = new WoffEntry(
                Tag:        ReadU32(woff, p),
                Offset:     (int)ReadU32(woff, p + 4),
                CompLength: (int)ReadU32(woff, p + 8),
                OrigLength: (int)ReadU32(woff, p + 12),
                Checksum:   ReadU32(woff, p + 16));
        }

        // Inflate each table (or copy when stored uncompressed: compLength == origLength).
        var tables = new byte[numTables][];
        for (int i = 0; i < numTables; i++)
        {
            var e = entries[i];
            if (e.CompLength == e.OrigLength)
            {
                tables[i] = woff.AsSpan(e.Offset, e.OrigLength).ToArray();
            }
            else
            {
                var outBuf = new byte[e.OrigLength];
                using var comp = new MemoryStream(woff, e.Offset, e.CompLength, writable: false);
                using var zlib = new ZLibStream(comp, CompressionMode.Decompress);
                ReadExactly(zlib, outBuf);
                tables[i] = outBuf;
            }
        }

        // The directory must be sorted by tag; the WOFF directory already is, and SfntWriter sorts regardless, so a
        // non-conforming producer still yields a valid sfnt.
        return SfntWriter.Build(flavor, [.. entries.Select((e, i) => new SfntWriter.Entry(e.Tag, e.Checksum, tables[i]))]);
    }

    private readonly record struct WoffEntry(uint Tag, int Offset, int CompLength, int OrigLength, uint Checksum);

    private static void ReadExactly(Stream s, byte[] buffer)
    {
        int read = 0;
        while (read < buffer.Length)
        {
            int n = s.Read(buffer, read, buffer.Length - read);
            if (n == 0) throw new InvalidDataException("WOFF table decompressed short.");
            read += n;
        }
    }

    private static uint ReadU32(byte[] b, int o) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(o, 4));
    private static ushort ReadU16(byte[] b, int o) => BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(o, 2));
}
