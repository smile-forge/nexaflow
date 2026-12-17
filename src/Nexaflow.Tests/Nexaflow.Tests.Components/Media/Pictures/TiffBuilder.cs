using System.Buffers.Binary;
using System.IO.Compression;
using Nexaflow.Media.Jbig2.Internal;
using Nexaflow.Media.Photoshop;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// Writes TIFFs as the specification lays them out, for tests of a reader: a header in either byte order, classic or BigTIFF; the strips or
/// tiles; then one directory of the tags given, the strips' or tiles' offsets and lengths added. And the compressions a strip is written
/// with — PackBits, LZW with TIFF's early change, Deflate, and the fax codings from the T.4 code tables.
/// </summary>
internal sealed class TiffBuilder
{
    private readonly SortedDictionary<int, (int Type, byte[] Bytes, long Count)> _tags = [];

    public bool BigEndian { get; init; }

    public bool BigTiff { get; init; }

    public TiffBuilder Short(int tag, params long[] values) => Numbers(tag, 3, 2, values);

    public TiffBuilder Long(int tag, params long[] values) => Numbers(tag, 4, 4, values);

    public TiffBuilder Undefined(int tag, byte[] bytes)
    {
        _tags[tag] = (7, bytes, bytes.Length);
        return this;
    }

    public TiffBuilder Rationals(int tag, params (uint Top, uint Bottom)[] values)
    {
        var bytes = new byte[values.Length * 8];
        for (var i = 0; i < values.Length; i++)
        {
            Write32(bytes.AsSpan(i * 8), values[i].Top);
            Write32(bytes.AsSpan((i * 8) + 4), values[i].Bottom);
        }
        _tags[tag] = (5, bytes, values.Length);
        return this;
    }

    /// <summary>The file: <paramref name="chunks"/> stored in order, their offsets and lengths under the strip or tile tags.</summary>
    public byte[] Build(IReadOnlyList<byte[]> chunks, bool tiled = false)
    {
        var header = BigTiff ? 16 : 8;
        using var file = new MemoryStream();
        file.Write(new byte[header]);
        var offsets = new long[chunks.Count];
        for (var c = 0; c < chunks.Count; c++)
        {
            offsets[c] = file.Position;
            file.Write(chunks[c]);
            if (file.Position % 2 == 1) file.WriteByte(0);
        }
        var offsetType = BigTiff ? 16 : 4;
        Numbers(tiled ? 324 : 273, offsetType, BigTiff ? 8 : 4, offsets);
        Numbers(tiled ? 325 : 279, offsetType, BigTiff ? 8 : 4, chunks.Select(c => (long)c.Length).ToArray());

        var directory = file.Position;
        var (countBytes, entryBytes, inline) = BigTiff ? (8, 20, 8) : (2, 12, 4);
        var after = directory + countBytes + (_tags.Count * entryBytes) + (BigTiff ? 8 : 4);
        var entries = new byte[after - directory];
        if (BigTiff) Write64(entries, (ulong)_tags.Count); else Write16(entries, (ushort)_tags.Count);
        var outOfLine = new MemoryStream();
        var e = 0;
        foreach (var (tag, (type, bytes, count)) in _tags)
        {
            var entry = entries.AsSpan(countBytes + (e++ * entryBytes));
            Write16(entry, (ushort)tag);
            Write16(entry[2..], (ushort)type);
            if (BigTiff) Write64(entry[4..], (ulong)count); else Write32(entry[4..], (uint)count);
            var value = entry[(BigTiff ? 12 : 8)..];
            if (bytes.Length <= inline)
            {
                bytes.CopyTo(value);
            }
            else
            {
                var at = after + outOfLine.Position;
                if (BigTiff) Write64(value, (ulong)at); else Write32(value, (uint)at);
                outOfLine.Write(bytes);
                if (outOfLine.Position % 2 == 1) outOfLine.WriteByte(0);
            }
        }
        file.Write(entries);
        file.Write(outOfLine.ToArray());

        var tiff = file.ToArray();
        tiff[0] = tiff[1] = (byte)(BigEndian ? 'M' : 'I');
        Write16(tiff.AsSpan(2), (ushort)(BigTiff ? 43 : 42));
        if (BigTiff)
        {
            Write16(tiff.AsSpan(4), 8);
            Write64(tiff.AsSpan(8), (ulong)directory);
        }
        else
        {
            Write32(tiff.AsSpan(4), (uint)directory);
        }
        return tiff;
    }

    private TiffBuilder Numbers(int tag, int type, int size, long[] values)
    {
        var bytes = new byte[values.Length * size];
        for (var i = 0; i < values.Length; i++)
        {
            var at = bytes.AsSpan(i * size);
            switch (size)
            {
                case 2: Write16(at, (ushort)values[i]); break;
                case 4: Write32(at, (uint)values[i]); break;
                default: Write64(at, (ulong)values[i]); break;
            }
        }
        _tags[tag] = (type, bytes, values.Length);
        return this;
    }

    private void Write16(Span<byte> at, ushort value)
    {
        if (BigEndian) BinaryPrimitives.WriteUInt16BigEndian(at, value); else BinaryPrimitives.WriteUInt16LittleEndian(at, value);
    }

    private void Write32(Span<byte> at, uint value)
    {
        if (BigEndian) BinaryPrimitives.WriteUInt32BigEndian(at, value); else BinaryPrimitives.WriteUInt32LittleEndian(at, value);
    }

    private void Write64(Span<byte> at, ulong value)
    {
        if (BigEndian) BinaryPrimitives.WriteUInt64BigEndian(at, value); else BinaryPrimitives.WriteUInt64LittleEndian(at, value);
    }

    /// <summary>Each row run-length coded by PackBits.</summary>
    public static byte[] PackBits(byte[] raw, int rowBytes) =>
        Enumerable.Range(0, raw.Length / rowBytes).SelectMany(r => PhotoshopChannels.PackBits(raw.AsSpan(r * rowBytes, rowBytes))).ToArray();

    public static byte[] Deflate(byte[] raw)
    {
        using var deflated = new MemoryStream();
        using (var zlib = new ZLibStream(deflated, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(raw);
        return deflated.ToArray();
    }

    /// <summary>TIFF's LZW, as libtiff writes it: codes widened a code early, the table cleared before it fills.</summary>
    public static byte[] Lzw(byte[] raw)
    {
        var bits = new Bits();
        var table = new Dictionary<int, int>();
        int width = 9, next = 258;
        bits.Put(256, width);
        if (raw.Length == 0)
        {
            bits.Put(257, width);
            return bits.Bytes();
        }

        int prefix = raw[0];
        for (var i = 1; i < raw.Length; i++)
        {
            var key = (prefix << 8) | raw[i];
            if (table.TryGetValue(key, out var known))
            {
                prefix = known;
                continue;
            }
            bits.Put(prefix, width);
            table[key] = next++;
            if (next == 1 << width && width < 12) width++;
            if (next == 4094)
            {
                bits.Put(256, width);
                (table, width, next) = ([], 9, 258);
            }
            prefix = raw[i];
        }
        bits.Put(prefix, width);
        if (++next == 1 << width && width < 12) width++;
        bits.Put(257, width);
        return bits.Bytes();
    }

    /// <summary>
    /// A bilevel picture — <paramref name="black"/> row by row — fax-coded: modified Huffman (compression 2), T.4 one-dimensional or with
    /// every other row two-dimensional (compression 3), or T.6 (compression 4).
    /// </summary>
    public static byte[] Fax(bool[] black, int width, int compression, bool twoDimensional)
    {
        var bits = new Bits();
        var rows = black.Length / width;
        var reference = Array.Empty<int>();
        for (var row = 0; row < rows; row++)
        {
            var changes = Changes(black.AsSpan(row * width, width));
            var twoD = compression == 4 || (twoDimensional && row % 2 == 1);
            if (compression == 3)
            {
                bits.Put(1, 12);                        // EOL
                if (twoDimensional) bits.Put(twoD ? 0 : 1, 1);
            }
            if (twoD) Code2D(bits, changes, reference, width); else Code1D(bits, changes, width);
            if (compression == 2) bits.Align();
            reference = changes;
        }
        if (compression == 4)
        {
            bits.Put(1, 12);
            bits.Put(1, 12);
        }
        return bits.Bytes();
    }

    private static int[] Changes(ReadOnlySpan<bool> row)
    {
        var changes = new List<int>();
        var black = false;
        for (var x = 0; x < row.Length; x++)
        {
            if (row[x] == black) continue;
            changes.Add(x);
            black = row[x];
        }
        return changes.ToArray();
    }

    private static void Code1D(Bits bits, int[] changes, int width)
    {
        var (at, white) = (0, true);
        foreach (var change in changes.Append(width))
        {
            Run(bits, change - at, white);
            (at, white) = (change, !white);
        }
    }

    private static void Code2D(Bits bits, int[] coding, int[] reference, int width)
    {
        int a0 = -1;
        var white = true;
        while (a0 < width)
        {
            var a1 = coding.FirstOrDefault(c => c > a0, width);
            var a2 = coding.FirstOrDefault(c => c > a1, width);
            var b = 0;
            while (b < reference.Length && (reference[b] <= a0 || (b % 2 == 0) != white)) b++;
            var b1 = b < reference.Length ? reference[b] : width;
            var b2 = b + 1 < reference.Length ? reference[b + 1] : width;

            if (b2 < a1)
            {
                bits.Put(0x1, 4);
                a0 = b2;
            }
            else if (Math.Abs(a1 - b1) <= 3)
            {
                var (length, word) = (a1 - b1) switch
                {
                    0 => (1, 0x1),
                    1 => (3, 0x3),
                    2 => (6, 0x3),
                    3 => (7, 0x3),
                    -1 => (3, 0x2),
                    -2 => (6, 0x2),
                    _ => (7, 0x2),
                };
                bits.Put(word, length);
                a0 = a1;
                white = !white;
            }
            else
            {
                bits.Put(0x1, 3);
                Run(bits, a1 - Math.Max(a0, 0), white);
                Run(bits, a2 - a1, !white);
                a0 = a2;
            }
        }
    }

    private static readonly Dictionary<int, (int Length, int Word)> WhiteCodes = Codes(MmrConstants.WhiteCodes);
    private static readonly Dictionary<int, (int Length, int Word)> BlackCodes = Codes(MmrConstants.BlackCodes);

    private static Dictionary<int, (int Length, int Word)> Codes(int[][] codes)
    {
        var table = new Dictionary<int, (int, int)>();
        foreach (var code in codes)
            if (code[2] >= 0) table.TryAdd(code[2], (code[0], code[1]));
        return table;
    }

    private static void Run(Bits bits, int run, bool white)
    {
        var codes = white ? WhiteCodes : BlackCodes;
        while (run >= 2560)
        {
            var (l, w) = codes[2560];
            bits.Put(w, l);
            run -= 2560;
        }
        if (run >= 64)
        {
            var (l, w) = codes[run / 64 * 64];
            bits.Put(w, l);
            run %= 64;
        }
        var (length, word) = codes[run];
        bits.Put(word, length);
    }

    private sealed class Bits
    {
        private readonly List<byte> _bytes = [];
        private int _held, _count;

        public void Put(int value, int count)
        {
            for (var i = count - 1; i >= 0; i--)
            {
                _held = (_held << 1) | ((value >> i) & 1);
                if (++_count == 8)
                {
                    _bytes.Add((byte)_held);
                    (_held, _count) = (0, 0);
                }
            }
        }

        public void Align()
        {
            while (_count != 0) Put(0, 1);
        }

        public byte[] Bytes()
        {
            Align();
            return [.. _bytes];
        }
    }
}
