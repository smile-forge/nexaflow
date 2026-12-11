namespace Nexaflow.Markdown.Hyphenation;

/// <summary>
/// A language's hyphenation patterns as Frank Liang set them out for TeX, and the words its writers hyphenate by hand: read once from the
/// text tex-hyphen publishes them in, into a tree of letters each pattern's points hang on.
/// <para>
/// A pattern is letters with digits between them — <c>.ach4</c>, <c>4l1g2</c> — a dot at either end standing for a word's edge. A word is
/// scored by every pattern found in it, each digit raising the score of the place it stands at; an odd score is a place the word may break.
/// </para>
/// <para>
/// The tree is held as flat arrays rather than nodes: each node's children one sorted stretch of letters, found by halving, and each pattern's
/// points one stretch of a single pool — so a language's patterns cost a few arrays, however many there are, and a word is scored without
/// making anything.
/// </para>
/// </summary>
internal sealed class HyphenationPatterns
{
    /// <summary>Where each node's children start in <see cref="_letters"/> and <see cref="_children"/>, and how many it has.</summary>
    private readonly int[] _first;
    private readonly int[] _count;

    /// <summary>Every node's children, a node's together and in the order of their letters.</summary>
    private readonly char[] _letters;
    private readonly int[] _children;

    /// <summary>Where each node's pattern's points start in <see cref="_points"/>, or less than nought where no pattern ends there.</summary>
    private readonly int[] _pointsAt;
    private readonly byte[] _points;

    /// <summary>The words hyphenated by hand, lower case, with the places each may break.</summary>
    private readonly Dictionary<string, int[]> _exceptions;

    private HyphenationPatterns(int[] first, int[] count, char[] letters, int[] children, int[] pointsAt, byte[] points, Dictionary<string, int[]> exceptions)
    {
        _first = first;
        _count = count;
        _letters = letters;
        _children = children;
        _pointsAt = pointsAt;
        _points = points;
        _exceptions = exceptions;
    }

    /// <summary>How many patterns it holds.</summary>
    public int Count { get; private init; }

    /// <summary>
    /// The patterns <paramref name="patterns"/> writes, whitespace between them, and the words <paramref name="exceptions"/> writes hyphenated
    /// by hand — as tex-hyphen's <c>.pat.txt</c> and <c>.hyp.txt</c> files are.
    /// </summary>
    public static HyphenationPatterns Read(string patterns, string? exceptions)
    {
        // Built as nodes first — each a map of its children and the points a pattern ending there gives — then laid flat.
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

        var first = new int[children.Count];
        var counts = new int[children.Count];
        var flatLetters = new List<char>();
        var flatChildren = new List<int>();
        var pointsAt = new int[children.Count];
        var pool = new List<byte>();

        for (var node = 0; node < children.Count; node++)
        {
            first[node] = flatLetters.Count;
            counts[node] = children[node].Count;

            foreach (var (letter, child) in children[node].OrderBy(static each => each.Key))
            {
                flatLetters.Add(letter);
                flatChildren.Add(child);
            }

            if (points[node] is { } given)
            {
                pointsAt[node] = pool.Count;
                pool.Add((byte)given.Length);
                pool.AddRange(given);
            }
            else
            {
                pointsAt[node] = -1;
            }
        }

        return new HyphenationPatterns(first, counts, [.. flatLetters], [.. flatChildren], pointsAt, [.. pool], Excepted(exceptions)) { Count = count };
    }

    /// <summary>The words written hyphenated by hand — <c>as-so-ciate</c> — by the word, with the places each may break.</summary>
    private static Dictionary<string, int[]> Excepted(string? exceptions)
    {
        var words = new Dictionary<string, int[]>(StringComparer.Ordinal);
        if (exceptions is null) return words;

        foreach (var written in exceptions.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var places = new List<int>();
            var word = new System.Text.StringBuilder(written.Length);

            foreach (var character in written)
            {
                if (character == '-') places.Add(word.Length);
                else word.Append(char.ToLowerInvariant(character));
            }

            words[word.ToString()] = [.. places];
        }

        return words;
    }

    /// <summary>The places a word written by hand may break, where <paramref name="lower"/> is one; null where it is not.</summary>
    public int[]? Exception(string lower) => _exceptions.GetValueOrDefault(lower);

    /// <summary>
    /// Scores <paramref name="dotted"/> — a word in lower case with a dot at either end — into <paramref name="scores"/>, one longer than it:
    /// every pattern found in it raises each place to its digit there, where that is higher.
    /// </summary>
    public void Score(ReadOnlySpan<char> dotted, Span<byte> scores)
    {
        for (var start = 0; start < dotted.Length; start++)
        {
            var node = 0;

            for (var at = start; at < dotted.Length; at++)
            {
                node = Child(node, dotted[at]);
                if (node < 0) break;

                var given = _pointsAt[node];
                if (given < 0) continue;

                var length = _points[given];
                for (var digit = 0; digit < length; digit++)
                {
                    var place = start + digit;
                    if (_points[given + 1 + digit] > scores[place]) scores[place] = _points[given + 1 + digit];
                }
            }
        }
    }

    /// <summary>The child of <paramref name="node"/> reached by <paramref name="letter"/>, or less than nought where none is.</summary>
    private int Child(int node, char letter)
    {
        var (low, high) = (_first[node], _first[node] + _count[node] - 1);

        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            var found = _letters[middle];

            if (found == letter) return _children[middle];
            if (found < letter) low = middle + 1;
            else high = middle - 1;
        }

        return -1;
    }
}
