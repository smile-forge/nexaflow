using Nexaflow.Features.Common.Search;

namespace Nexaflow.Features.WindowsSearch.Services;

/// <summary>
/// What the Search page asks of the Windows Search index: the rows for a query, and how much of a folder it covers and by
/// which rules. The page's one way to the index, so what this machine has indexed is never something its behaviour is proven by.
/// </summary>
internal interface ISearchIndex : IDisposable
{
    /// <summary>The rows under <paramref name="root"/>, with where they came from.</summary>
    Task<SearchResults> SearchAsync(ParsedQuery parsed, string root, CancellationToken ct, int maxResults = 500);

    /// <summary>The rows on every one of <paramref name="drives"/>, with where they came from.</summary>
    Task<SearchResults> SearchAcrossAsync(ParsedQuery parsed, IReadOnlyList<string> drives, CancellationToken ct, int maxResults = 500);

    IndexCoverageKind Coverage(string path);

    IReadOnlyList<IndexScopeRule> RulesFor(string path);
}

/// <summary>This machine's index: <see cref="WindowsSearchService"/> for the rows, its crawl scope for the coverage.</summary>
internal sealed class WindowsIndex : ISearchIndex
{
    private readonly IndexCoverageReader _coverage = new();

    public Task<SearchResults> SearchAsync(ParsedQuery parsed, string root, CancellationToken ct, int maxResults = 500)
        => WindowsSearchService.SearchWithOriginAsync(parsed, root, ct, maxResults);

    public Task<SearchResults> SearchAcrossAsync(ParsedQuery parsed, IReadOnlyList<string> drives, CancellationToken ct, int maxResults = 500)
        => WindowsSearchService.SearchAcrossWithOriginAsync(parsed, drives, ct, maxResults);

    public IndexCoverageKind Coverage(string path) => _coverage.Coverage(path);

    public IReadOnlyList<IndexScopeRule> RulesFor(string path) => _coverage.RulesFor(path);

    public void Dispose() => _coverage.Dispose();
}
