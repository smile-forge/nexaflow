using System.Buffers.Binary;

namespace Nexaflow.Media.Tiff;

/// <summary>
/// A TIFF's first image file directory, read from its header — classic TIFF and BigTIFF, either byte order — as the tags its entries
/// hold. It reads EXIF too, which is a TIFF inside a JPEG's APP1 segment (<see cref="ExifOrientation"/>).
/// </summary>
internal sealed class TiffDirectory
{
    private readonly ReadOnlyMemory<byte> _file;
    private readonly Dictionary<int, (int Type, long Count, long At)> _entries;

    private TiffDirectory(ReadOnlyMemory<byte> file, bool bigEndian, Dictionary<int, (int Type, long Count, long At)> entries)
    {
        _file = file;
        BigEndian = bigEndian;
        _entries = entries;
    }

    /// <summary>Whether the file's numbers are stored most significant byte first ("MM").</summary>
    public bool BigEndian { get; }

    /// <summary>The first directory of <paramref name="file"/>; null where it is no TIFF.</summary>
    /// <exception cref="InvalidDataException">It begins as a TIFF but its directory cannot be read.</exception>
    public static TiffDirectory? Read(ReadOnlyMemory<byte> file)
    {
        var bytes = file.Span;
        if (bytes.Length < 8) return null;
        bool bigEndian;
        if (bytes[0] == 'I' && bytes[1] == 'I') bigEndian = false;
        else if (bytes[0] == 'M' && bytes[1] == 'M') bigEndian = true;
        else return null;

        var magic = U16(bytes[2..], bigEndian);
        var big = magic == 43;
        if (magic != 42 && !big) return null;
        if (big && (bytes.Length < 16 || U16(bytes[4..], bigEndian) != 8)) throw new InvalidDataException("The BigTIFF header is malformed.");

        var at = big ? (long)U64(bytes[8..], bigEndian) : U32(bytes[4..], bigEndian);
        var (countBytes, entryBytes, inline) = big ? (8, 20, 8) : (2, 12, 4);
        if (at < 8 || at > bytes.Length - countBytes) throw new InvalidDataException("The TIFF's first directory lies outside the file.");

        var count = big ? (long)U64(bytes[(int)at..], bigEndian) : U16(bytes[(int)at..], bigEndian);
        if (count > (bytes.Length - at - countBytes) / entryBytes) throw new InvalidDataException("The TIFF's first directory runs past its end.");

        var entries = new Dictionary<int, (int Type, long Count, long At)>();
        for (var e = 0; e < count; e++)
        {
            var entry = bytes[(int)(at + countBytes + (e * entryBytes))..];
            var tag = U16(entry, bigEndian);
            var type = U16(entry[2..], bigEndian);
            var values = big ? (long)Math.Min(U64(entry[4..], bigEndian), long.MaxValue) : U32(entry[4..], bigEndian);
            var size = TypeSize(type);
            if (size == 0) continue;   // a type this does not know is passed over, as the specification asks
            var length = values * size;
            if (values > int.MaxValue || length > int.MaxValue) continue;
            var valueAt = length <= inline
                ? at + countBytes + (e * entryBytes) + (big ? 12 : 8)
                : big ? (long)Math.Min(U64(entry[12..], bigEndian), long.MaxValue) : U32(entry[8..], bigEndian);
            if (valueAt < 0 || valueAt + length > bytes.Length) continue;
            entries.TryAdd(tag, (type, values, valueAt));
        }

        return new TiffDirectory(file, bigEndian, entries);
    }

    public bool Has(int tag) => _entries.ContainsKey(tag);

    /// <summary>The whole numbers a tag holds; null where the directory has no such tag, or it holds no numbers.</summary>
    public long[]? Numbers(int tag)
    {
        if (!_entries.TryGetValue(tag, out var entry)) return null;
        var bytes = _file.Span[(int)entry.At..];
        var numbers = new long[entry.Count];
        for (var i = 0; i < numbers.Length; i++)
        {
            numbers[i] = entry.Type switch
            {
                1 or 7 => bytes[i],
                6 => (sbyte)bytes[i],
                3 => U16(bytes[(i * 2)..], BigEndian),
                8 => (short)U16(bytes[(i * 2)..], BigEndian),
                4 or 13 => U32(bytes[(i * 4)..], BigEndian),
                9 => (int)U32(bytes[(i * 4)..], BigEndian),
                16 or 18 => (long)Math.Min(U64(bytes[(i * 8)..], BigEndian), long.MaxValue),
                17 => (long)U64(bytes[(i * 8)..], BigEndian),
                _ => long.MinValue,
            };
            if (numbers[i] == long.MinValue) return null;
        }
        return numbers;
    }

    /// <summary>The first number a tag holds, or <paramref name="otherwise"/>.</summary>
    public long Number(int tag, long otherwise) => Numbers(tag) is [var first, ..] ? first : otherwise;

    /// <summary>The real numbers a tag holds, rationals divided out; null where it has none.</summary>
    public double[]? Reals(int tag)
    {
        if (!_entries.TryGetValue(tag, out var entry)) return null;
        if (entry.Type is not (5 or 10 or 11 or 12)) return Numbers(tag)?.Select(n => (double)n).ToArray();
        var bytes = _file.Span[(int)entry.At..];
        var reals = new double[entry.Count];
        for (var i = 0; i < reals.Length; i++)
        {
            reals[i] = entry.Type switch
            {
                5 => U32(bytes[(i * 8)..], BigEndian) / (double)Math.Max(1u, U32(bytes[((i * 8) + 4)..], BigEndian)),
                10 => (int)U32(bytes[(i * 8)..], BigEndian) / (double)Math.Max(1, (int)U32(bytes[((i * 8) + 4)..], BigEndian)),
                11 => BitConverter.Int32BitsToSingle((int)U32(bytes[(i * 4)..], BigEndian)),
                _ => BitConverter.Int64BitsToDouble((long)U64(bytes[(i * 8)..], BigEndian)),
            };
        }
        return reals;
    }

    /// <summary>A tag's bytes as the file holds them; null where it has none.</summary>
    public ReadOnlyMemory<byte>? Bytes(int tag) =>
        _entries.TryGetValue(tag, out var entry) ? _file.Slice((int)entry.At, (int)(entry.Count * TypeSize(entry.Type))) : (ReadOnlyMemory<byte>?)null;

    /// <summary>The picture's EXIF orientation, 1 to 8; 1 where it states none, or one outside them.</summary>
    public int Orientation => Number(274, 1) is var turned and >= 1 and <= 8 ? (int)turned : 1;

    private static int TypeSize(int type) => type switch
    {
        1 or 2 or 6 or 7 => 1,
        3 or 8 => 2,
        4 or 9 or 11 or 13 => 4,
        5 or 10 or 12 or 16 or 17 or 18 => 8,
        _ => 0,
    };

    private static ushort U16(ReadOnlySpan<byte> at, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(at) : BinaryPrimitives.ReadUInt16LittleEndian(at);

    private static uint U32(ReadOnlySpan<byte> at, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt32BigEndian(at) : BinaryPrimitives.ReadUInt32LittleEndian(at);

    private static ulong U64(ReadOnlySpan<byte> at, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt64BigEndian(at) : BinaryPrimitives.ReadUInt64LittleEndian(at);
}
