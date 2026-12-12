using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Nexaflow.Markdown.Hyphenation;

/// <summary>
/// The image a language's hyphenation patterns are compiled into — at build, by Nexaflow.HyphenationCompiler, which compiles this same file —
/// and read in place from: the tree of letters each pattern's points hang on, and the words hyphenated by hand, laid out as arrays a reader
/// takes as spans over the bytes, so nothing is parsed or made when a language is first wanted.
/// <para>
/// Little-endian, each section starting on four bytes. A header of eight numbers — the signature <c>NXHY</c>, the version, then how many
/// nodes, patterns, bytes of points, words hyphenated by hand, letters of those words and places they break — then:
/// </para>
/// <list type="bullet">
/// <item>each node's first child, one more than there are nodes: the nodes are numbered breadth first, the root nought, so a node's children
/// are the nodes from its first child up to the next node's, in the order of their letters;</item>
/// <item>where each node's pattern's points start in the pool, or less than nought where no pattern ends there;</item>
/// <item>the letter leading into each node, sixteen bits;</item>
/// <item>the pool of points, each pattern's a count and then its digits;</item>
/// <item>where each word hyphenated by hand starts among the words' letters, and where its places start among the places, each one more
/// than there are words; the words' letters, sixteen bits, the words in ordinal order; and the places, a byte each.</item>
/// </list>
/// </summary>
internal static class HyphenationImage
{
    /// <summary><c>NXHY</c>, as the first four bytes read little-endian.</summary>
    public const uint Signature = 0x5948584E;

    /// <summary>The layout this file writes and reads; an image of another is refused rather than misread.</summary>
    public const ushort Version = 1;

    /// <summary>
    /// The image of the patterns <paramref name="patterns"/> writes, whitespace between them, and the words <paramref name="exceptions"/>
    /// writes hyphenated by hand — as tex-hyphen's <c>.pat.txt</c> and <c>.hyp.txt</c> files are.
    /// </summary>
    public static byte[] Written(string patterns, string? exceptions)
    {
        // Built as nodes first — each a map of its children and the points a pattern ending there gives — then numbered breadth first.
        var children = new List<Dictionary<char, int>> { new() };
        var points = new List<byte[]?> { null };
        var count = 0;

        foreach (var pattern in patterns.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var letters = new List<char>(pattern.Length);
            var digits = new List<byte> { 0 };

            foreach (var character in pattern)
            {
                if (character is >= '0' and <= '9')
                {
                    digits[^1] = (byte)(character - '0');
                }
                else
                {
                    letters.Add(char.ToLowerInvariant(character));
                    digits.Add(0);
                }
            }

            if (digits.Count > byte.MaxValue) throw new InvalidDataException($"The pattern '{pattern}' is longer than a pattern may be.");

            var node = 0;
            foreach (var letter in letters)
            {
                if (!children[node].TryGetValue(letter, out var next))
                {
                    next = children.Count;
                    children.Add([]);
                    points.Add(null);
                    children[node][letter] = next;
                }

                node = next;
            }

            points[node] = [.. digits];
            count++;
        }

        var nodes = children.Count;
        var order = new List<int>(nodes) { 0 };
        var firstChildren = new int[nodes + 1];
        var leading = new char[nodes];

        for (var at = 0; at < order.Count; at++)
        {
            firstChildren[at] = order.Count;
            foreach (var (letter, child) in children[order[at]].OrderBy(static each => each.Key))
            {
                leading[order.Count] = letter;
                order.Add(child);
            }
        }

        firstChildren[nodes] = nodes;

        var pointsAt = new int[nodes];
        var pool = new List<byte>();
        for (var at = 0; at < nodes; at++)
        {
            if (points[order[at]] is { } given)
            {
                pointsAt[at] = pool.Count;
                pool.Add((byte)given.Length);
                pool.AddRange(given);
            }
            else
            {
                pointsAt[at] = -1;
            }
        }

        var words = Excepted(exceptions);
        var layout = new HyphenationLayout(nodes, count, pool.Count, words.Count, words.Sum(static word => word.Key.Length), words.Sum(static word => word.Value.Length));
        var image = new byte[layout.Length];

        BinaryPrimitives.WriteUInt32LittleEndian(image, Signature);
        BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(4), Version);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(8), nodes);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(12), count);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(16), pool.Count);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(20), layout.Exceptions);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(24), layout.WordLetters);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(28), layout.WordPlaces);

        for (var at = 0; at <= nodes; at++) BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(layout.FirstChildrenAt + at * 4), firstChildren[at]);
        for (var at = 0; at < nodes; at++) BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(layout.PointsAtAt + at * 4), pointsAt[at]);
        for (var at = 0; at < nodes; at++) BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(layout.LettersAt + at * 2), leading[at]);
        pool.CopyTo(image, layout.PoolAt);

        var (wordLetter, wordPlace) = (0, 0);
        for (var at = 0; at < words.Count; at++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(layout.WordStartsAt + at * 4), wordLetter);
            BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(layout.PlaceStartsAt + at * 4), wordPlace);

            foreach (var character in words[at].Key) BinaryPrimitives.WriteUInt16LittleEndian(image.AsSpan(layout.WordsAt + wordLetter++ * 2), character);
            foreach (var breaks in words[at].Value) image[layout.PlacesAt + wordPlace++] = breaks;
        }

        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(layout.WordStartsAt + words.Count * 4), wordLetter);
        BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(layout.PlaceStartsAt + words.Count * 4), wordPlace);
        return image;
    }

    /// <summary>The words written hyphenated by hand — <c>as-so-ciate</c> — lower case and in ordinal order, each with the places it may break.</summary>
    private static List<KeyValuePair<string, byte[]>> Excepted(string? exceptions)
    {
        if (exceptions is null) return [];
        var words = new Dictionary<string, byte[]>(StringComparer.Ordinal);

        foreach (var written in exceptions.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var places = new List<byte>();
            var word = new StringBuilder(written.Length);

            foreach (var character in written)
            {
                if (character != '-')
                {
                    word.Append(char.ToLowerInvariant(character));
                }
                else if (word.Length > byte.MaxValue)
                {
                    throw new InvalidDataException($"The word '{written}' is longer than a word hyphenated by hand may be.");
                }
                else
                {
                    places.Add((byte)word.Length);
                }
            }

            words[word.ToString()] = [.. places];
        }

        return [.. words.OrderBy(static word => word.Key, StringComparer.Ordinal)];
    }

    /// <summary>The layout of <paramref name="image"/>, read from its header; refused where it is not an image of this version, or is cut short.</summary>
    public static HyphenationLayout Read(ReadOnlySpan<byte> image)
    {
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("Hyphenation images are read in place, which needs a little-endian machine.");
        if (image.Length < HyphenationLayout.HeaderLength || BinaryPrimitives.ReadUInt32LittleEndian(image) != Signature)
            throw new InvalidDataException("Not a hyphenation image.");

        var version = BinaryPrimitives.ReadUInt16LittleEndian(image[4..]);
        if (version != Version) throw new InvalidDataException($"A hyphenation image of version {version}, where {Version} is read.");

        Span<int> counts = stackalloc int[6];
        for (var at = 0; at < counts.Length; at++)
        {
            counts[at] = BinaryPrimitives.ReadInt32LittleEndian(image[(8 + at * 4)..]);
            if (counts[at] < 0) throw new InvalidDataException("A hyphenation image whose header counts less than nought.");
        }

        if (counts[0] < 1) throw new InvalidDataException("A hyphenation image with no root.");

        HyphenationLayout layout;
        try
        {
            layout = new HyphenationLayout(counts[0], counts[1], counts[2], counts[3], counts[4], counts[5]);
        }
        catch (OverflowException)
        {
            throw new InvalidDataException("A hyphenation image whose header counts more than an image may hold.");
        }

        if (layout.Length > image.Length) throw new InvalidDataException("A hyphenation image cut short.");
        return layout;
    }
}

/// <summary>
/// Where each section of a hyphenation image starts, from the counts its header gives — the one place the layout is decided, so the image
/// is written and read the same way.
/// </summary>
internal readonly struct HyphenationLayout
{
    /// <summary>The signature, the version and six counts.</summary>
    public const int HeaderLength = 32;

    public HyphenationLayout(int nodes, int patterns, int pool, int exceptions, int wordLetters, int wordPlaces)
    {
        (Nodes, Patterns, Pool, Exceptions, WordLetters, WordPlaces) = (nodes, patterns, pool, exceptions, wordLetters, wordPlaces);

        checked
        {
            FirstChildrenAt = HeaderLength;
            PointsAtAt = Aligned(FirstChildrenAt + (nodes + 1) * 4);
            LettersAt = Aligned(PointsAtAt + nodes * 4);
            PoolAt = Aligned(LettersAt + nodes * 2);
            WordStartsAt = Aligned(PoolAt + pool);
            PlaceStartsAt = Aligned(WordStartsAt + (exceptions + 1) * 4);
            WordsAt = Aligned(PlaceStartsAt + (exceptions + 1) * 4);
            PlacesAt = Aligned(WordsAt + wordLetters * 2);
            Length = Aligned(PlacesAt + wordPlaces);
        }
    }

    public int Nodes { get; }
    public int Patterns { get; }
    public int Pool { get; }
    public int Exceptions { get; }
    public int WordLetters { get; }
    public int WordPlaces { get; }

    public int FirstChildrenAt { get; }
    public int PointsAtAt { get; }
    public int LettersAt { get; }
    public int PoolAt { get; }
    public int WordStartsAt { get; }
    public int PlaceStartsAt { get; }
    public int WordsAt { get; }
    public int PlacesAt { get; }

    /// <summary>The image's whole length.</summary>
    public int Length { get; }

    /// <summary>Each node's first child, and after the last the count of nodes.</summary>
    public ReadOnlySpan<int> FirstChildren(ReadOnlySpan<byte> image) => MemoryMarshal.Cast<byte, int>(image.Slice(FirstChildrenAt, (Nodes + 1) * 4));

    /// <summary>Where each node's pattern's points start in <see cref="PointsOf"/>, or less than nought.</summary>
    public ReadOnlySpan<int> PointsStarts(ReadOnlySpan<byte> image) => MemoryMarshal.Cast<byte, int>(image.Slice(PointsAtAt, Nodes * 4));

    /// <summary>The letter leading into each node.</summary>
    public ReadOnlySpan<char> Letters(ReadOnlySpan<byte> image) => MemoryMarshal.Cast<byte, char>(image.Slice(LettersAt, Nodes * 2));

    /// <summary>The pool of points.</summary>
    public ReadOnlySpan<byte> PointsOf(ReadOnlySpan<byte> image) => image.Slice(PoolAt, Pool);

    /// <summary>Where each word hyphenated by hand starts among <see cref="Words"/>, one more than there are words.</summary>
    public ReadOnlySpan<int> WordStarts(ReadOnlySpan<byte> image) => MemoryMarshal.Cast<byte, int>(image.Slice(WordStartsAt, (Exceptions + 1) * 4));

    /// <summary>Where each word's places start among <see cref="Places"/>, one more than there are words.</summary>
    public ReadOnlySpan<int> PlaceStarts(ReadOnlySpan<byte> image) => MemoryMarshal.Cast<byte, int>(image.Slice(PlaceStartsAt, (Exceptions + 1) * 4));

    /// <summary>The words hyphenated by hand, their letters one after another, the words in ordinal order.</summary>
    public ReadOnlySpan<char> Words(ReadOnlySpan<byte> image) => MemoryMarshal.Cast<byte, char>(image.Slice(WordsAt, WordLetters * 2));

    /// <summary>The places those words break, a byte each.</summary>
    public ReadOnlySpan<byte> Places(ReadOnlySpan<byte> image) => image.Slice(PlacesAt, WordPlaces);

    private static int Aligned(int at) => checked((at + 3) & ~3);
}
