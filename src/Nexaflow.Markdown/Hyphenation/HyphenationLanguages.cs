namespace Nexaflow.Markdown.Hyphenation;

/// <summary>A language's hyphenation: the patterns it is read by, by their tex-hyphen name, and the fewest letters it leaves either side of a break.</summary>
public sealed record HyphenationLanguage(string Patterns, int Left, int Right);

/// <summary>
/// The languages whose hyphenation patterns are carried — tex-hyphen's files, embedded as resources — and which a language and country is
/// hyphenated by: American English for <c>en</c> and <c>en-US</c>, British English for the Commonwealth's, French for every French.
/// Another language is a row here and its files in the project.
/// </summary>
internal static class HyphenationLanguages
{
    /// <summary>The patterns carried, by name: the fewest letters before and after a break each sets, as its file says for typesetting.</summary>
    private static readonly Dictionary<string, HyphenationLanguage> Carried = new(StringComparer.Ordinal)
    {
        ["en-us"] = new("en-us", 2, 3),
        ["en-gb"] = new("en-gb", 2, 3),
        ["fr"] = new("fr", 2, 2),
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
            _ => null,
        };

        return name is not null && Carried.TryGetValue(name, out var found) ? found : null;
    }

    /// <summary>The text of the embedded file named <paramref name="name"/> — <c>en-us.pat</c>, <c>en-us.hyp</c> — or null where none is carried.</summary>
    public static string? Text(string name)
    {
        using var stream = typeof(HyphenationLanguages).Assembly.GetManifestResourceStream($"Nexaflow.Markdown.Hyphenation.{name}");
        if (stream is null) return null;

        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
