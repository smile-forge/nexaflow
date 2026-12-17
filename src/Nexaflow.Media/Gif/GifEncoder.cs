using System.Buffers.Binary;

namespace Nexaflow.Media.Gif;

/// <summary>
/// Writes a picture as a GIF with no imaging library: a GIF89a of one frame, its colours in one table of up to 256, its pixels
/// LZW-compressed as the format has them. A picture of 256 colours or fewer is written exactly. One of more has 256 chosen by median
/// cut — the colours split again and again across the widest spread of the part holding the most, each part's colour the mean of the
/// pixels in it — and each pixel is written as the nearest of them, undithered. Transparency is not written: a GIF can make one
/// palette entry clear, and this chooses none.
/// </summary>
public static class GifEncoder
{
    private const int MostColours = 256;

    /// <summary>The most codes LZW in a GIF holds, twelve bits' worth.</summary>
    private const int MostCodes = 4096;

    /// <summary>
    /// The picture <paramref name="bgra"/> holds, row by row, four bytes a pixel: blue, green, red, then an alpha, which is not written.
    /// </summary>
    public static byte[] EncodeBgra(ReadOnlySpan<byte> bgra, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, ushort.MaxValue);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, ushort.MaxValue);
        if (bgra.Length != width * height * 4)
            throw new ArgumentException($"{width}x{height} BGRA takes {width * height * 4} bytes, not {bgra.Length}.", nameof(bgra));

        var colours = new int[width * height];
        for (var i = 0; i < colours.Length; i++) colours[i] = (bgra[(i * 4) + 2] << 16) | (bgra[(i * 4) + 1] << 8) | bgra[i * 4];

        var (palette, indices) = Exactly(colours) ?? MedianCut.Chosen(colours, MostColours);
        var bits = 1;
        while (1 << bits < palette.Length) bits++;

        using var output = new MemoryStream();
        output.Write("GIF89a"u8);
        Span<byte> screen = stackalloc byte[7];
        BinaryPrimitives.WriteUInt16LittleEndian(screen, (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(screen[2..], (ushort)height);
        screen[4] = (byte)(0x80 | (7 << 4) | (bits - 1));   // a global table of 2^bits colours, each eight bits a channel
        output.Write(screen);
        for (var c = 0; c < 1 << bits; c++)
        {
            var colour = c < palette.Length ? palette[c] : 0;
            output.WriteByte((byte)(colour >> 16));
            output.WriteByte((byte)(colour >> 8));
            output.WriteByte((byte)colour);
        }

        Span<byte> image = stackalloc byte[10];
        image[0] = 0x2C;
        BinaryPrimitives.WriteUInt16LittleEndian(image[5..], (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(image[7..], (ushort)height);
        output.Write(image);

        var smallest = Math.Max(2, bits);
        output.WriteByte((byte)smallest);
        Compress(indices, smallest, output);
        output.WriteByte(0x3B);
        return output.ToArray();
    }

    /// <summary>The picture's colours as they are and each pixel's place among them; null where there are more than a GIF holds.</summary>
    private static (int[] Palette, byte[] Indices)? Exactly(int[] colours)
    {
        var places = new Dictionary<int, byte>();
        var indices = new byte[colours.Length];
        for (var i = 0; i < colours.Length; i++)
        {
            if (!places.TryGetValue(colours[i], out var place))
            {
                if (places.Count == MostColours) return null;
                place = (byte)places.Count;
                places.Add(colours[i], place);
            }
            indices[i] = place;
        }

        var palette = new int[places.Count];
        foreach (var (colour, place) in places) palette[place] = colour;
        return (palette, indices);
    }

    /// <summary>
    /// <paramref name="indices"/> LZW-compressed as GIF has it, in sub-blocks of at most 255 bytes ended by an empty one: codes from
    /// <paramref name="smallest"/> + 1 bits wide growing to twelve, the table cleared when it is full, as the GIF specification's own
    /// encoder does.
    /// </summary>
    private static void Compress(byte[] indices, int smallest, Stream output)
    {
        var writer = new CodeWriter(output);
        int clear = 1 << smallest, end = clear + 1;
        int width = smallest + 1, widest = (1 << width) - 1, next = end + 1;
        var clearing = false;
        var table = new Dictionary<int, int>();

        void Output(int code)
        {
            writer.Write(code, width);
            if (clearing)
            {
                (width, clearing) = (smallest + 1, false);
                widest = (1 << width) - 1;
            }
            else if (next > widest)
            {
                width++;
                widest = width == 12 ? MostCodes : (1 << width) - 1;
            }
        }

        Output(clear);
        int prefix = indices[0];
        for (var i = 1; i < indices.Length; i++)
        {
            var key = (prefix << 8) | indices[i];
            if (table.TryGetValue(key, out var known))
            {
                prefix = known;
                continue;
            }

            Output(prefix);
            prefix = indices[i];
            if (next < MostCodes)
            {
                table[key] = next++;
            }
            else
            {
                table.Clear();
                (next, clearing) = (end + 1, true);
                Output(clear);
            }
        }

        Output(prefix);
        Output(end);
        writer.Finish();
    }

    /// <summary>Codes packed from the least significant bit up, handed on in sub-blocks of up to 255 bytes.</summary>
    private sealed class CodeWriter(Stream output)
    {
        private readonly byte[] _block = new byte[255];
        private int _filled, _held, _heldBits;

        public void Write(int code, int bits)
        {
            _held |= code << _heldBits;
            _heldBits += bits;
            while (_heldBits >= 8)
            {
                Put((byte)_held);
                _held >>= 8;
                _heldBits -= 8;
            }
        }

        /// <summary>The bits left over, the last sub-block and the empty one that ends the image's data.</summary>
        public void Finish()
        {
            if (_heldBits > 0) Put((byte)_held);
            (_held, _heldBits) = (0, 0);
            Flush();
            output.WriteByte(0);
        }

        private void Put(byte value)
        {
            _block[_filled++] = value;
            if (_filled == _block.Length) Flush();
        }

        private void Flush()
        {
            if (_filled == 0) return;
            output.WriteByte((byte)_filled);
            output.Write(_block, 0, _filled);
            _filled = 0;
        }
    }
}
