using Nexaflow.Features.WindowsSearch;
using Nexaflow.Features.WindowsSearch.Services;

namespace Nexaflow.Tests.Features.WindowsSearch;

/// <summary>A search index that holds what a test says it does. The Windows Search index is never asked.</summary>
internal sealed class FakeSearchIndex : ISearchIndex
{
    /// <summary>The files the index knows: every query of it finds these.</summary>
    public List<string> Holds { get; } = [];

    /// <summary>True for an index whose service is not running.</summary>
    public bool Down { get; set; }

    public IndexCoverageKind Covers { get; set; } = IndexCoverageKind.Full;

    /// <summary>Where each query asked was asked.</summary>
    public List<string> Asked { get; } = [];

    public Task<SearchResults> SearchAsync(ParsedQuery parsed, string root, CancellationToken ct, int maxResults = 500)
    {
        Asked.Add(root);
        return Task.FromResult(Answer());
    }

    public Task<SearchResults> SearchAcrossAsync(ParsedQuery parsed, IReadOnlyList<string> drives, CancellationToken ct, int maxResults = 500)
    {
        Asked.Add(string.Join('|', drives));
        return Task.FromResult(Answer());
    }

    public IndexCoverageKind Coverage(string path) => Covers;

    public IReadOnlyList<IndexScopeRule> RulesFor(string path) => [new(path, IsIncluded: true, IsDefault: false)];

    public void Dispose() { }

    private SearchResults Answer() => Down
        ? new([], SearchOrigin.IndexUnavailable)
        : new([.. Holds.Select(path => new SearchResultEntry
        {
            FilePath  = path,
            FileName  = Path.GetFileName(path),
            Directory = Path.GetDirectoryName(path) ?? string.Empty,
        })], SearchOrigin.Index);
}
