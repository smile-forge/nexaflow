using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Nexaflow.Markdown.Hyphenation;

/// <summary>
/// Where a word in one language may be hyphenated, by Liang's patterns for it: the places a word may break at the end of a line, each a hyphen
/// drawn before it. One for each language that has patterns, read the first time a word in that language asks, and shared from then on.
/// <para>
/// Any document format can ask it — an OpenDocument's paragraphs now, a Word document's or a rich text's later — since what it answers is a
/// fact about the word and its language, not about the document.
/// </para>
/// </summary>
public sealed class Hyphenator
{
    private static readonly ConcurrentDictionary<string, Lazy<Hyphenator>> Read = new(StringComparer.Ordinal);

    private readonly HyphenationPatterns _patterns;

    private Hyphenator(HyphenationLanguage language, HyphenationPatterns patterns)
    {
        Language = language;
        _patterns = patterns;
    }

    /// <summary>The patterns it hyphenates by, and the fewest letters its language leaves either side of a break.</summary>
    public HyphenationLanguage Language { get; }

    /// <summary>
    /// The hyphenator for words of <paramref name="language"/> as spoken in <paramref name="country"/> — <c>en</c> and <c>GB</c>, <c>fr</c> —
    /// or null where no patterns are carried for it.
    /// </summary>
    public static Hyphenator? For(string? language, string? country = null) =>
        HyphenationLanguages.Of(language, country) is { } found ? Read.GetOrAdd(found.Patterns, _ => new Lazy<Hyphenator>(() => Loaded(found))).Value : null;

    private static Hyphenator Loaded(HyphenationLanguage language) =>
        new(language, HyphenationPatterns.Read(HyphenationLanguages.Text(language.Patterns + ".pat")!, HyphenationLanguages.Text(language.Patterns + ".hyp")));

    /// <summary>
    /// The places <paramref name="word"/> — its letters alone, no space or mark round them — may break, each the count of its letters before
    /// the break: at least <paramref name="left"/> letters before it and <paramref name="right"/> after it, the language's own fewest where
    /// either is not said. None for a word its patterns cannot read the same way it is written — one written in decomposed letters.
    /// </summary>
    public IReadOnlyList<int> Points(ReadOnlySpan<char> word, int? left = null, int? right = null)
    {
        var before = Math.Max(1, left ?? Language.Left);
        var after = Math.Max(1, right ?? Language.Right);
        if (word.Length < before + after) return [];

        var lower = string.Create(word.Length, word, static (into, from) => from.ToLowerInvariant(into));
        if (!lower.IsNormalized(NormalizationForm.FormC)) return [];

        var places = new List<int>();

        if (_patterns.Exception(lower) is { } written)
        {
            foreach (var place in written)
                if (place >= before && place <= word.Length - after) places.Add(place);

            return places;
        }

        // The word between dots standing for its edges, scored by every pattern in it; an odd score before a letter is a break before it.
        Span<char> dotted = word.Length <= 254 ? stackalloc char[word.Length + 2] : new char[word.Length + 2];
        dotted[0] = '.';
        lower.AsSpan().CopyTo(dotted[1..]);
        dotted[^1] = '.';

        Span<byte> scores = dotted.Length < 256 ? stackalloc byte[dotted.Length + 1] : new byte[dotted.Length + 1];
        scores.Clear();
        _patterns.Score(dotted, scores);

        for (var place = before; place <= word.Length - after; place++)
            if ((scores[place + 1] & 1) == 1) places.Add(place);

        return places;
    }

    /// <summary><paramref name="word"/> written with a hyphen at every place it may break — what tests and tools read most easily.</summary>
    public string Hyphenated(string word, int? left = null, int? right = null)
    {
        var said = new StringBuilder(word.Length + 8);
        var last = 0;

        foreach (var place in Points(word, left, right))
        {
            said.Append(word, last, place - last).Append('-');
            last = place;
        }

        return said.Append(word, last, word.Length - last).ToString();
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Language.Patterns}: {_patterns.Count} patterns");
}
