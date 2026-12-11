using System.Reflection;

namespace Nexaflow.Markdown.Hyphenation;

/// <summary>
/// A language's hyphenation patterns as Frank Liang set them out for TeX, and the words its writers hyphenate by hand: read in place from
/// the image they were compiled into at build (<see cref="HyphenationImage"/>), a tree of letters each pattern's points hang on.
/// <para>
/// A pattern is letters with digits between them — <c>.ach4</c>, <c>4l1g2</c> — a dot at either end standing for a word's edge. A word is
/// scored by every pattern found in it, each digit raising the score of the place it stands at; an odd score is a place the word may break.
/// </para>
/// <para>
/// An embedded image is read where the assembly is mapped, so a language costs nothing to load and holds no memory of its own; one made
/// any other way is held in an array that never moves. Either way a word is scored without making anything.
/// </para>
/// </summary>
internal sealed unsafe class HyphenationPatterns
{
    /// <summary>The image: in the mapped assembly, or in <see cref="_held"/>.</summary>
    private readonly byte* _image;

    private readonly int _length;

    /// <summary>The array the image is held in when it is not the assembly's — pinned, so <see cref="_image"/> stays where it points.</summary>
    private readonly byte[]? _held;

    private readonly HyphenationLayout _layout;

    private HyphenationPatterns(byte* image, int length, byte[]? held)
    {
        _layout = HyphenationImage.Read(new ReadOnlySpan<byte>(image, length));
        _image = image;
        _length = length;
        _held = held;
    }

    /// <summary>How many patterns it holds.</summary>
    public int Count => _layout.Patterns;

    /// <summary>Whether its image is read where the assembly is mapped, rather than held in an array of its own.</summary>
    public bool Mapped => _held is null;

    /// <summary>
    /// The patterns <paramref name="assembly"/> embeds as <paramref name="name"/>, read where the assembly is mapped; null where it embeds none.
    /// </summary>
    public static HyphenationPatterns? Embedded(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name);

        // A resource of a loaded assembly is a stream over its mapped image, which lasts as long as the assembly does: closing the stream
        // lets go of the stream alone.
        if (stream is UnmanagedMemoryStream mapped) return new HyphenationPatterns(mapped.PositionPointer, checked((int)mapped.Length), null);
        if (stream is null) return null;

        var held = GC.AllocateUninitializedArray<byte>(checked((int)stream.Length), pinned: true);
        stream.ReadExactly(held);
        return Over(held);
    }

    /// <summary>The patterns <paramref name="image"/> holds, copied.</summary>
    public static HyphenationPatterns Of(ReadOnlySpan<byte> image)
    {
        var held = GC.AllocateUninitializedArray<byte>(image.Length, pinned: true);
        image.CopyTo(held);
        return Over(held);
    }

    /// <summary>
    /// The patterns <paramref name="patterns"/> writes, whitespace between them, and the words <paramref name="exceptions"/> writes hyphenated
    /// by hand — as tex-hyphen's <c>.pat.txt</c> and <c>.hyp.txt</c> files are — compiled as the build compiles them.
    /// </summary>
    public static HyphenationPatterns Read(string patterns, string? exceptions) => Of(HyphenationImage.Written(patterns, exceptions));

    /// <summary>The patterns an array allocated pinned holds: it never moves, so its address outlives the statement fixing it.</summary>
    private static HyphenationPatterns Over(byte[] pinned)
    {
        fixed (byte* image = pinned) return new HyphenationPatterns(image, pinned.Length, pinned);
    }

    /// <summary>
    /// The places <paramref name="lower"/> — a word in lower case — breaks, where its writers hyphenate it by hand, each the count of its
    /// letters before the break; false where they do not.
    /// </summary>
    public bool HandHyphenated(ReadOnlySpan<char> lower, out ReadOnlySpan<byte> places)
    {
        var image = new ReadOnlySpan<byte>(_image, _length);
        var starts = _layout.WordStarts(image);
        var words = _layout.Words(image);
        var (low, high) = (0, _layout.Exceptions - 1);

        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            var order = words[starts[middle]..starts[middle + 1]].SequenceCompareTo(lower);

            if (order == 0)
            {
                var placed = _layout.PlaceStarts(image);
                places = _layout.Places(image)[placed[middle]..placed[middle + 1]];
                return true;
            }

            if (order < 0) low = middle + 1;
            else high = middle - 1;
        }

        places = default;
        return false;
    }

    /// <summary>
    /// Scores <paramref name="dotted"/> — a word in lower case with a dot at either end — into <paramref name="scores"/>, one longer than it:
    /// every pattern found in it raises each place to its digit there, where that is higher.
    /// </summary>
    public void Score(ReadOnlySpan<char> dotted, Span<byte> scores)
    {
        var image = new ReadOnlySpan<byte>(_image, _length);
        var firstChildren = _layout.FirstChildren(image);
        var letters = _layout.Letters(image);
        var pointsStarts = _layout.PointsStarts(image);
        var pool = _layout.PointsOf(image);

        for (var start = 0; start < dotted.Length; start++)
        {
            var node = 0;

            for (var at = start; at < dotted.Length; at++)
            {
                node = Child(firstChildren, letters, node, dotted[at]);
                if (node < 0) break;

                var given = pointsStarts[node];
                if (given < 0) continue;

                var points = pool.Slice(given + 1, pool[given]);
                for (var digit = 0; digit < points.Length; digit++)
                {
                    var place = start + digit;
                    if (points[digit] > scores[place]) scores[place] = points[digit];
                }
            }
        }
    }

    /// <summary>The child of <paramref name="node"/> reached by <paramref name="letter"/>, or less than nought where none is.</summary>
    private static int Child(ReadOnlySpan<int> firstChildren, ReadOnlySpan<char> letters, int node, char letter)
    {
        var (low, high) = (firstChildren[node], firstChildren[node + 1] - 1);

        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            var found = letters[middle];

            if (found == letter) return middle;
            if (found < letter) low = middle + 1;
            else high = middle - 1;
        }

        return -1;
    }
}
