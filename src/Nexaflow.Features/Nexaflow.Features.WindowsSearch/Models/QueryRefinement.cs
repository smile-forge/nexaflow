using Nexaflow.Search;

namespace Nexaflow.Features.WindowsSearch.Models;

/// <summary>
/// How a refinement joins the query a page is answering, and whether the index's answer to a query still has to be judged.
/// <para>
/// A query is kept as its TERMS, never as its rendered text: the text is lossy on exactly the terms that need the index
/// most — read back, "kind:document" or "/ma(ths)/" are literal characters to look for — so every refinement is merged term
/// by term, and the post-filter is the merged request itself.
/// </para>
/// </summary>
public static class QueryRefinement
{
    /// <summary>What was asked, then what narrows it. A page with no query yet takes the refinement as its query.</summary>
    public static SearchRequest Combine(SearchRequest? previous, SearchRequest refinement) =>
        previous is { Terms.Count: > 0 }
            ? previous with { Terms = [.. previous.Terms, .. refinement.Terms] }
            : refinement;

    /// <summary>True when the index query is only a superset — a regex, a glob, or several terms — so the rows it returns
    /// still have to be judged against the real query.</summary>
    public static bool NeedsPostFilter(SearchRequest request) =>
        request.Terms.Count > 1 ||
        request.Terms.Any(t => t.Kind == SearchTermKind.Regex || t.HasWildcards);

    /// <summary>The request rows are judged against after the index answers <paramref name="request"/>; null when the
    /// index answers it exactly.</summary>
    public static SearchRequest? PostFilterFor(SearchRequest request) => NeedsPostFilter(request) ? request : null;
}
