using Nexaflow.Media.Jbig2.Internal;

namespace Nexaflow.Media.Tiff;

/// <summary>The fax codings a TIFF compresses a bilevel picture with.</summary>
internal enum FaxCoding
{
    /// <summary>Compression 2: CCITT modified Huffman, each row one-dimensional and begun on a byte, no EOLs.</summary>
    ModifiedHuffman,

    /// <summary>Compression 3: ITU-T T.4, rows after EOLs, one-dimensional or — where T4Options says so — two-dimensional by a tag bit.</summary>
    T4,

    /// <summary>Compression 4: ITU-T T.6, every row two-dimensional, no EOLs.</summary>
    T6,
}

/// <summary>
/// Decodes a fax-coded strip or tile (ITU-T T.4 and T.6) into rows of one bit a pixel, most significant first, 1 where a pixel is black,
/// each row begun on a byte — the codes read through tables of their next thirteen bits, built from the run and mode codes the JBIG2
/// decoder's MMR reads (<see cref="MmrConstants"/>), which are the same.
/// </summary>
internal static class FaxDecoder
{
    private const int Peek = 13;

    private static readonly int[] WhiteRuns = Table(MmrConstants.WhiteCodes);
    private static readonly int[] BlackRuns = Table(MmrConstants.BlackCodes);
    private static readonly int[] Modes = Table(MmrConstants.ModeCodes);

    /// <summary>
    /// <paramref name="rows"/> rows of <paramref name="width"/> pixels from <paramref name="coded"/>, its bits taken most significant first.
    /// </summary>
    /// <param name="twoDimensional">For T.4, whether T4Options lets a row be coded two-dimensionally.</param>
    /// <exception cref="InvalidDataException">The data holds a code no fax coding has, or one this does not read (uncompressed mode).</exception>
    public static byte[] Decode(ReadOnlySpan<byte> coded, int width, int rows, FaxCoding coding, bool twoDimensional)
    {
        var rowBytes = (width + 7) / 8;
        var decoded = new byte[rowBytes * rows];
        var bits = new BitReader(coded);

        // A row is held as the places inside it where its colour changes, starting white: one at an even place turns it black.
        var reference = new int[width + 2];
        var current = new int[width + 2];
        var referenceCount = 0;

        for (var row = 0; row < rows; row++)
        {
            var twoD = coding == FaxCoding.T6;
            if (coding == FaxCoding.T4)
            {
                // An EOL — eleven zeros or more, the fill before it, then a one — begins a row; where T4Options allows, a bit after it
                // says whether the row is one-dimensional (1) or two (0).
                if (bits.SkipEol() && twoDimensional) twoD = bits.Take(1) == 0;
            }

            if (bits.Exhausted)
            {
                // The data stopped: the rows it did not reach stay white, as a fax machine that lost the line prints them.
                break;
            }

            var count = twoD ? Row2D(ref bits, reference, referenceCount, current, width) : Row1D(ref bits, current, width);
            Fill(decoded.AsSpan(row * rowBytes, rowBytes), current, count, width);
            (reference, current) = (current, reference);
            referenceCount = count;

            if (coding == FaxCoding.ModifiedHuffman) bits.Align();
        }

        return decoded;
    }

    /// <summary>A one-dimensional row: runs of white and black in turn, from white; how many changes it has.</summary>
    private static int Row1D(ref BitReader bits, int[] changes, int width)
    {
        var (at, count, white) = (0, 0, true);
        while (at < width)
        {
            at = Math.Min(width, at + Run(ref bits, white));
            if (at < width) Change(changes, ref count, at);
            white = !white;
        }
        return count;
    }

    /// <summary>A two-dimensional row, each change coded against the row above (T.4, 4.2.1.3); how many changes it has.</summary>
    private static int Row2D(ref BitReader bits, int[] reference, int referenceCount, int[] changes, int width)
    {
        var (a0, count, white) = (-1, 0, true);
        var b = 0;
        while (a0 < width)
        {
            // b1: the first change on the row above past a0 to the colour opposite a0's; b2 the change after it. A change at an even
            // place turns white to black.
            while (b < referenceCount && (reference[b] <= a0 || (b % 2 == 0) != white)) b++;
            var b1 = b < referenceCount ? reference[b] : width;
            var b2 = b + 1 < referenceCount ? reference[b + 1] : width;

            var mode = Code(ref bits, Modes);
            switch (mode)
            {
                case MmrConstants.CodeP:
                    a0 = b2;
                    break;
                case MmrConstants.CodeH:
                {
                    var start = Math.Max(a0, 0);
                    var first = Math.Min(width, start + Run(ref bits, white));
                    var second = Math.Min(width, first + Run(ref bits, !white));
                    if (first < width) Change(changes, ref count, first);
                    if (second < width) Change(changes, ref count, second);
                    a0 = second;
                    break;
                }
                case >= MmrConstants.CodeV0 and <= MmrConstants.CodeVL3:
                {
                    var shift = mode switch
                    {
                        MmrConstants.CodeV0 => 0,
                        MmrConstants.CodeVR1 => 1,
                        MmrConstants.CodeVR2 => 2,
                        MmrConstants.CodeVR3 => 3,
                        MmrConstants.CodeVL1 => -1,
                        MmrConstants.CodeVL2 => -2,
                        _ => -3,
                    };
                    var a1 = Math.Clamp(b1 + shift, 0, width);
                    if (a1 < Math.Max(a0, 0)) throw new InvalidDataException("A fax-coded row moves back on itself.");
                    if (a1 < width) Change(changes, ref count, a1);
                    a0 = a1;
                    white = !white;
                    if (b > 0) b--;   // b1 for the next change may lie before this one's
                    break;
                }
                default:
                    throw new InvalidDataException("A fax-coded row holds a mode this does not read.");
            }
        }
        return count;
    }

    private static void Change(int[] changes, ref int count, int at)
    {
        if (count == changes.Length) throw new InvalidDataException("A fax-coded row changes colour more often than it has pixels.");
        changes[count++] = at;
    }

    /// <summary>A whole run of one colour: make-up codes, as many as it takes, then a terminating one.</summary>
    private static int Run(ref BitReader bits, bool white)
    {
        var run = 0;
        while (true)
        {
            var code = Code(ref bits, white ? WhiteRuns : BlackRuns);
            if (code < 0) throw new InvalidDataException("A fax-coded row holds a run this does not read.");
            run += code;
            if (code < 64) return run;
        }
    }

    private static int Code(ref BitReader bits, int[] table)
    {
        var entry = table[bits.Peek(Peek)];
        if (entry == 0)
        {
            if (bits.Exhausted) return MmrConstants.Eol;
            throw new InvalidDataException("Fax-coded data holds a code no fax coding has.");
        }
        bits.Skip(entry & 0xF);
        return (entry >> 4) - 16;
    }

    /// <summary>The black runs between <paramref name="changes"/> set in a row's bits.</summary>
    private static void Fill(Span<byte> row, int[] changes, int count, int width)
    {
        for (var c = 0; c < count; c += 2)
        {
            var from = changes[c];
            var to = c + 1 < count ? changes[c + 1] : width;
            for (var x = from; x < to; x++) row[x >> 3] |= (byte)(0x80 >> (x & 7));
        }
    }

    /// <summary>
    /// Every thirteen-bit pattern mapped to the code it begins with: its meaning plus 16, shifted past four bits of its length, or 0 where
    /// no code begins it.
    /// </summary>
    private static int[] Table(int[][] codes)
    {
        var table = new int[1 << Peek];
        foreach (var code in codes)
        {
            var (length, word, meaning) = (code[0], code[1], code[2]);
            if (meaning == MmrConstants.Invalid) continue;
            var first = word << (Peek - length);
            for (var fill = 0; fill < 1 << (Peek - length); fill++) table[first + fill] = ((meaning + 16) << 4) | length;
        }
        return table;
    }

    /// <summary>The coded bits, most significant first.</summary>
    private ref struct BitReader(ReadOnlySpan<byte> bytes)
    {
        private readonly ReadOnlySpan<byte> _bytes = bytes;
        private long _at;

        public readonly bool Exhausted => _at >= (long)_bytes.Length * 8;

        public readonly int Peek(int count)
        {
            var value = 0;
            for (var i = 0; i < count; i++)
            {
                var bit = _at + i;
                var set = bit < (long)_bytes.Length * 8 && (_bytes[(int)(bit >> 3)] & (0x80 >> (int)(bit & 7))) != 0;
                value = (value << 1) | (set ? 1 : 0);
            }
            return value;
        }

        public void Skip(int count) => _at += count;

        public int Take(int count)
        {
            var value = Peek(count);
            Skip(count);
            return value;
        }

        public void Align() => _at = (_at + 7) & ~7L;

        /// <summary>Passes over an EOL and the fill before it, if one comes next; whether one did.</summary>
        public bool SkipEol()
        {
            var zeros = 0;
            while (!Exhausted && Peek(1) == 0)
            {
                zeros++;
                Skip(1);
            }
            if (zeros >= 11 && !Exhausted)
            {
                Skip(1);
                return true;
            }
            _at -= zeros;
            return false;
        }
    }
}
