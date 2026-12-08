using Nexaflow.Search;

namespace Nexaflow.Features.WindowsApps.Models;

/// <summary>
/// What the installed-apps list is narrowed to, by application name: nothing, words typed into the filter box, a search the
/// AI bar ran (words or a pattern), or the exact set of apps an assistant picked. Only the name is matched, never the
/// publisher, so "Contoso" finds the apps called that rather than everything Contoso published.
/// </summary>
public sealed class AppNameFilter
{
    private readonly string? _words;
    private readonly SearchRequest? _request;
    private readonly IReadOnlySet<string>? _names;

    private AppNameFilter(string? words, SearchRequest? request, IReadOnlySet<string>? names)
    {
        _words   = words;
        _request = request;
        _names   = names;
    }

    /// <summary>Every app shown.</summary>
    public static AppNameFilter None { get; } = new(null, null, null);

    /// <summary>The apps whose name holds <paramref name="words"/>, ignoring case. Blank words narrow nothing.</summary>
    public static AppNameFilter Typed(string? words) =>
        string.IsNullOrWhiteSpace(words) ? None : new(words.Trim(), null, null);

    /// <summary>The apps a search from the AI bar matches, as it says to match them.</summary>
    public static AppNameFilter Searched(SearchRequest request) => new(null, request, null);

    /// <summary>Exactly the apps named, ignoring case: the set an assistant chose to show.</summary>
    public static AppNameFilter Pinned(IEnumerable<string> names) =>
        new(null, null, names.ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>False only for <see cref="None"/>: the list may be showing fewer apps than were found.</summary>
    public bool NarrowsAnything => _words is not null || _request is not null || _names is not null;

    public bool Matches(string name)
    {
        if (_names is not null) return _names.Contains(name);
        if (_request is not null) return _request.Matches(name);
        return _words is null || name.Contains(_words, StringComparison.OrdinalIgnoreCase);
    }
}
