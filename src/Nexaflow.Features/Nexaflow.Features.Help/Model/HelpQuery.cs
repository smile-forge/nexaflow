using System.Diagnostics.CodeAnalysis;

using Nexaflow.Features.Common.Search;
using Nexaflow.Search;

namespace Nexaflow.Features.Help;

/// <summary>A search of the help as it can run: what finds the matches, and the words the search chip says it looks for.</summary>
/// <param name="Matcher">Finds the matches in a page's text — the same one the page shown is marked with.</param>
/// <param name="Term">The search as written back to the reader, in the search syntax.</param>
internal readonly record struct HelpQuery(TextSearchMatcher Matcher, string Term)
{
    /// <summary>Reads what was typed in the search box: <c>split pane</c>, <c>pan*</c>, <c>/F[0-9]+/</c>.</summary>
    public static bool TryRead(string typed, out HelpQuery query, [NotNullWhen(false)] out string? error)
        => TryRead(SearchSyntax.ParseRequest(typed), out query, out error);

    /// <summary>Reads a search already parsed — the AI bar's <c>?term</c>, or the assistant's search_page; false, with why, when it
    /// cannot run (a regular expression that does not compile).</summary>
    public static bool TryRead(SearchRequest request, out HelpQuery query, [NotNullWhen(false)] out string? error)
    {
        if (!TextSearchMatcher.TryCreate(request, out var matcher, out error))
        {
            query = default;
            return false;
        }

        query = new HelpQuery(matcher, SearchSyntax.Format(request));
        return true;
    }
}
