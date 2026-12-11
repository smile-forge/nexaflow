namespace Nexaflow.Markdown.Hyphenation;

/// <summary>A language's hyphenation: the patterns it is read by, by their tex-hyphen name, and the fewest letters it leaves either side of a break.</summary>
public sealed record HyphenationLanguage(string Patterns, int Left, int Right);

/// <summary>
/// The languages whose hyphenation patterns are carried — tex-hyphen's files, compiled at build into images embedded as resources — and
/// which a language and country is hyphenated by: American English for <c>en</c> and <c>en-US</c>, British English for the Commonwealth's,
/// French for every French, and German for every German by its reformed spelling. Another language is a row here and a
/// <c>HyphenationLanguage</c> in the project.
/// </summary>
internal static class HyphenationLanguages
{
    /// <summary>The patterns carried, by name: the fewest letters before and after a break each sets, as its file says for typesetting.</summary>
    private static readonly Dictionary<string, HyphenationLanguage> Carried = new(StringComparer.Ordinal)
    {
        ["en-us"] = new("en-us", 2, 3),
        ["en-gb"] = new("en-gb", 2, 3),
        ["fr"] = new("fr", 2, 2),
        ["de-1996"] = new("de-1996", 2, 2),
    };

    /// <summary>The countries whose English is written as Britain's.</summary>
    private static readonly HashSet<string> British = new(StringComparer.OrdinalIgnoreCase) { "GB", "UK", "IE", "AU", "NZ", "ZA", "IN", "HK", "SG", "MT", "JM" };

    /// <summary>
    /// The patterns a word in <paramref name="language"/> as spoken in <paramref name="country"/> is hyphenated by — each a code, case
    /// ignored, the country optional — or null where none are carried.
    /// </summary>
    public static HyphenationLanguage? Of(string? language, string? country)
    {
        if (string.IsNullOrWhiteSpace(language)) return null;

        // A tag written whole — en-GB, fr_CA — is its language and its country.
        var parts = language.Split('-', '_');
        var spoken = parts[0].ToLowerInvariant();
        var where = parts.Length > 1 ? parts[1] : country;

        var name = spoken switch
        {
            "en" => where is not null && British.Contains(where) ? "en-gb" : "en-us",
            "fr" => "fr",
            "de" => "de-1996",
            _ => null,
        };

        return name is not null && Carried.TryGetValue(name, out var found) ? found : null;
    }

    /// <summary>The patterns <paramref name="language"/> is hyphenated by, read in place from the image the build embedded for it.</summary>
    public static HyphenationPatterns Patterns(HyphenationLanguage language) =>
        HyphenationPatterns.Embedded(typeof(HyphenationLanguages).Assembly, $"Nexaflow.Markdown.Hyphenation.{language.Patterns}.hyph")
        ?? throw new InvalidOperationException($"No hyphenation image is embedded for '{language.Patterns}', which is carried: the build compiles one for each HyphenationLanguage in Nexaflow.Markdown.csproj.");
}
