using Nexaflow.Search;

namespace Nexaflow.Features.SystemInfo.Models;

/// <summary>
/// What a list page's filter box and its <c>?</c> search narrow a list of named rows to. The box and the search share
/// this one rule, so the same string never gives two answers depending on where it was typed.
/// <para>
/// The most specific narrowing wins: the names an agent pinned, then a compiled query, then the text typed in the box.
/// Each judges every field the page matches on — a service's name and display name, a variable's name and value.
/// </para>
/// </summary>
/// <param name="nameOf">The row's identity, which a pin names it by.</param>
/// <param name="fieldsOf">The fields a query and the typed text are matched against.</param>
public sealed class NamedRowFilter<T>(Func<T, string> nameOf, Func<T, IEnumerable<string>> fieldsOf)
{
    private SearchRequest? _query;
    private HashSet<string>? _pinned;

    /// <summary>The text in the box: what narrows the list while no search stands behind it.</summary>
    public string Text { get; set; } = "";

    /// <summary>Whether a search — a query or an agent's pins — narrows the list rather than the typed text.</summary>
    public bool IsSearching => _query is not null || _pinned is not null;

    /// <summary>Narrows to the rows <paramref name="query"/> matches, in place of any pins.</summary>
    public void Query(SearchRequest query)
    {
        _query  = query;
        _pinned = null;
    }

    /// <summary>Narrows to exactly the rows named in <paramref name="names"/>, in place of any query.</summary>
    public void Pin(IEnumerable<string> names)
    {
        _pinned = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        _query  = null;
    }

    /// <summary>Drops the query or the pins, leaving the typed text to narrow the list.</summary>
    public void DropSearch()
    {
        _query  = null;
        _pinned = null;
    }

    /// <summary>Whether <paramref name="row"/> stays in the list.</summary>
    public bool Keeps(T row)
    {
        if (_pinned is not null) return _pinned.Contains(nameOf(row));
        if (_query is not null)  return Hits(_query, row);
        if (string.IsNullOrWhiteSpace(Text)) return true;

        var typed = Text.Trim();
        return fieldsOf(row).Any(field => field.Contains(typed, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Whether <paramref name="query"/> matches any of <paramref name="row"/>'s fields.</summary>
    public bool Hits(SearchRequest query, T row) => fieldsOf(row).Any(query.Matches);

    /// <summary>Whether <paramref name="names"/> holds <paramref name="row"/>'s name.</summary>
    public bool IsNamed(IReadOnlySet<string> names, T row) => names.Contains(nameOf(row));
}
