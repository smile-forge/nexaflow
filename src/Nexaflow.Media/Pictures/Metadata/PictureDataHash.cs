using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Nexaflow.Media.Pictures.Metadata;

/// <summary>
/// A picture known by its picture alone: the image data its file holds — a JPEG's scan, a PNG's IDAT chunks, a WebP's bitstream,
/// a TIFF's strips or tiles — and none of the metadata beside it. Rating a photo, titling it or tagging it, in Nexaflow or in any
/// other tool, rewrites only metadata, so it leaves the photo the same picture: its edits still its edits, what the picture tools
/// made of it still found. As the whole file was, the image data is sampled — its length, its first and last 64 KB — and found by
/// seeking, so the picture is not read. A file of no format known here is known by all of it.
/// </summary>
public static class PictureDataHash
{
    private const int SampleBytes = 64 * 1024;

    /// <summary>The hash of a file held in memory.</summary>
    public static string Of(byte[] file)
    {
        using var stream = new MemoryStream(file, writable: false);
        return Of(stream);
    }

    public static string Of(Stream file)
    {
        var ranges = ImageData(file) ?? [(0, file.Length)];
        long total = 0;
        foreach (var (_, length) in ranges) total += length;

        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> size = stackalloc byte[8];
        BinaryPrimitives.WriteInt64LittleEndian(size, total);
        sha.AppendData(size);

        var buffer = new byte[SampleBytes];
        Append(file, sha, buffer, ranges, 0, Math.Min(SampleBytes, total));
        if (total > SampleBytes)
        {
            long from = Math.Max(SampleBytes, total - SampleBytes);
            Append(file, sha, buffer, ranges, from, total - from);
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    /// <summary>Where the picture's data lies in the file, in order; null where the format is none this knows.</summary>
    private static List<(long Start, long Length)>? ImageData(Stream file)
    {
        Span<byte> header = stackalloc byte[12];
        file.Position = 0;
        int read = file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        try
        {
            var head = header[..read];
            var ranges =
                head.StartsWith(PngMetadata.Signature) ? Chunks(file, 8, bigEndian: true, typeFirst: false, ["IHDR", "IDAT"])
              : head is [0xFF, 0xD8, 0xFF, ..] ? Jpeg(file)
              : head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8) ? Chunks(file, 12, bigEndian: false, typeFirst: true, ["VP8 ", "VP8L", "ALPH", "ANIM", "ANMF"])
              : head is [(byte)'I', (byte)'I', 42, 0, ..] or [(byte)'M', (byte)'M', 0, 42, ..] ? Tiff(file)
              : null;
            return ranges is { Count: > 0 } ? ranges : null;
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }

    /// <summary>A JPEG's picture: from its first scan to the end, what follows the metadata segments.</summary>
    private static List<(long, long)>? Jpeg(Stream file)
    {
        file.Position = 2;
        Span<byte> marker = stackalloc byte[4];
        while (true)
        {
            long at = file.Position;
            file.ReadExactly(marker);
            if (marker[0] != 0xFF) return null;
            if (marker[1] == 0xDA) return [(at, file.Length - at)];
            file.Position = at + 2 + BinaryPrimitives.ReadUInt16BigEndian(marker[2..]);
        }
    }

    /// <summary>The data of the chunks named <paramref name="picture"/>, a PNG's or a RIFF file's, skipping every other.</summary>
    private static List<(long, long)> Chunks(Stream file, long start, bool bigEndian, bool typeFirst, string[] picture)
    {
        var ranges = new List<(long, long)>();
        file.Position = start;
        Span<byte> chunk = stackalloc byte[8];
        while (file.Position + 8 <= file.Length)
        {
            file.ReadExactly(chunk);
            var lengthBytes = typeFirst ? chunk[4..] : chunk[..4];
            var type = Encoding.ASCII.GetString(typeFirst ? chunk[..4] : chunk[4..]);
            long length = bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(lengthBytes) : BinaryPrimitives.ReadUInt32LittleEndian(lengthBytes);
            if (Array.IndexOf(picture, type) >= 0) ranges.Add((file.Position, length));
            if (type == "IEND") break;
            file.Position += typeFirst ? length + (length & 1) : length + 4;   // RIFF pads to even; PNG ends each with a CRC
        }
        return ranges;
    }

    /// <summary>A TIFF's picture: the strips, or the tiles, its first directory lists.</summary>
    private static List<(long, long)>? Tiff(Stream file)
    {
        Span<byte> header = stackalloc byte[8];
        file.Position = 0;
        file.ReadExactly(header);
        bool big = header[0] == (byte)'M';
        if (U16(header[2..], big) != 42) return null;
        file.Position = U32(header[4..], big);

        Span<byte> count = stackalloc byte[2];
        file.ReadExactly(count);
        int entries = U16(count, big);
        var raw = new byte[entries * 12];
        file.ReadExactly(raw);

        uint[]? offsets = null, lengths = null;
        for (int i = 0; i < entries; i++)
        {
            var entry = raw.AsSpan(i * 12, 12);
            switch (U16(entry, big))
            {
                case 273 or 324: offsets = Values(file, entry, big); break;   // strip, or tile, offsets
                case 279 or 325: lengths = Values(file, entry, big); break;   // and their lengths
            }
        }
        if (offsets is null || lengths is null) return null;
        var ranges = new List<(long, long)>(offsets.Length);
        for (int i = 0; i < Math.Min(offsets.Length, lengths.Length); i++) ranges.Add((offsets[i], lengths[i]));
        return ranges;
    }

    /// <summary>An entry's values, SHORT or LONG, inline where they fit in four bytes and where it points otherwise.</summary>
    private static uint[] Values(Stream file, ReadOnlySpan<byte> entry, bool big)
    {
        ushort type = U16(entry[2..], big);
        int size = type == 3 ? 2 : 4;
        uint count = Math.Min(U32(entry[4..], big), 1u << 20);
        var data = new byte[count * size];
        if (data.Length <= 4) entry.Slice(8, data.Length).CopyTo(data);
        else
        {
            long back = file.Position;
            file.Position = U32(entry[8..], big);
            file.ReadExactly(data);
            file.Position = back;
        }
        var values = new uint[count];
        for (int i = 0; i < count; i++) values[i] = size == 2 ? U16(data.AsSpan(i * 2), big) : U32(data.AsSpan(i * 4), big);
        return values;
    }

    /// <summary><paramref name="length"/> bytes from <paramref name="from"/> in the ranges laid end to end, into the hash.</summary>
    private static void Append(Stream file, IncrementalHash sha, byte[] buffer, List<(long Start, long Length)> ranges, long from, long length)
    {
        foreach (var (start, size) in ranges)
        {
            if (length <= 0) return;
            if (from >= size) { from -= size; continue; }
            long take = Math.Min(size - from, length);
            file.Position = start + from;
            int read = file.ReadAtLeast(buffer.AsSpan(0, (int)Math.Min(take, buffer.Length)), (int)Math.Min(take, buffer.Length), throwOnEndOfStream: false);
            sha.AppendData(buffer, 0, read);
            length -= take;
            from = 0;
        }
    }

    private static ushort U16(ReadOnlySpan<byte> at, bool big) => big ? BinaryPrimitives.ReadUInt16BigEndian(at) : BinaryPrimitives.ReadUInt16LittleEndian(at);

    private static uint U32(ReadOnlySpan<byte> at, bool big) => big ? BinaryPrimitives.ReadUInt32BigEndian(at) : BinaryPrimitives.ReadUInt32LittleEndian(at);
}
