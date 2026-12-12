using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.ProductManager.Model;
using Nexaflow.Features.ProductManager.Services;
using Nexaflow.Localization;
using Nexaflow.Search;

namespace Nexaflow.Features.ProductManager.ViewModels;

/// <summary>
/// The results page answering <c>?</c> itself — a second search runs here rather than opening a third tab.
/// <para>
/// Both halves of the page honour the whole query: a pattern is compiled once and used for the node names and the source
/// lines alike, and a case-sensitive request re-filters the graph's always-insensitive grep rather than quietly ignoring the
/// flag (see <see cref="GraphTextSearch"/>).
/// </para>
/// </summary>
public sealed partial class ProductSearchViewModel : ISearchable
{
    public string SearchTargetDescription =>
        $"the knowledge graph of '{Path.GetFileName(ProductRoot.TrimEnd('\\', '/'))}' — "
      + "node names (features, types, members, files) and the source behind them";

    /// <summary>Whether the chip offers previous/next. Never: the page IS the result list, so there is nowhere to step to.</summary>
    public bool HasSearchMatches => false;

    [ObservableProperty] private bool _isSearchActive;
    [ObservableProperty] private int _searchMatchCount;
    [ObservableProperty] private string _currentSearchTerm = string.Empty;

    public async Task<SearchOutcome> SearchAsync(SearchRequest request, bool display, CancellationToken ct)
    {
        if (request.HasNameOnlyTerms)
            return SearchOutcome.Unsupported(Str.Get("ProductManager.Search.Outcome.NameFilters"));

        if (request.Terms.Count == 0 || request.Text.Trim().Length == 0)
            return SearchOutcome.Unsupported(Str.Get("ProductManager.Search.Outcome.Empty"));

        if (GraphTextSearch.TryCompile(request) is null)
            return SearchOutcome.Unsupported(Str.Format("ProductManager.Search.Outcome.InvalidRegexFormat", request.Text));

        if (display)
        {
            Query = request.Text.Trim();
            var outcome = await RunAndShowAsync(request, ct);
            CurrentSearchTerm = SearchSyntax.Format(request);
            SearchMatchCount  = Results.Count;
            IsSearchActive    = true;      // a zero-match search is still a result the reader should see
            return outcome;
        }

        // Not displaying: the same passes, without touching the page the reader is looking at.
        var found = await Task.Run(() => _search.Run(request, ct), ct).ConfigureAwait(false);
        return OutcomeOf(found, Rows(found));
    }

    /// <summary>A search of a graph that is not there says so, rather than that it matched nothing.</summary>
    private static SearchOutcome OutcomeOf(GraphSearchResult found, IReadOnlyCollection<ProductSearchRow> rows)
        => found.Failure == GraphSearchFailure.NoGraph
            ? SearchOutcome.None(Str.Get("ProductManager.Search.Outcome.NoGraph"))
            : Outcome(rows);

    private static SearchOutcome Outcome(IReadOnlyCollection<ProductSearchRow> rows) =>
        rows.Count == 0
            ? SearchOutcome.None()
            : SearchOutcome.Found([.. rows.Select(r => new SearchHit(
                  r.NodeId,                                     // the id every graph tool takes
                  $"[{r.Kind}] {r.Label}",
                  r.IsSourceHit ? $"{r.Detail} — {r.Text}" : r.Detail))]);

    /// <summary>Narrows the page to the rows the agent kept, by node id.</summary>
    public Task<bool> ShowResultsAsync(IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        var ids = hits.Select(h => h.Id).ToHashSet(StringComparer.Ordinal);
        if (ids.Count == 0) return Task.FromResult(false);

        var kept = Results.Where(r => ids.Contains(r.NodeId)).ToList();
        if (kept.Count == 0) return Task.FromResult(false);

        Results.Clear();
        foreach (var row in kept) Results.Add(row);

        SearchMatchCount = Results.Count;
        IsSearchActive   = true;
        if (CurrentSearchTerm.Length == 0) CurrentSearchTerm = Str.Format("ProductManager.Search.Status.SelectedFormat", kept.Count);
        StatusText = Str.Format("ProductManager.Search.Status.KeptFormat", kept.Count);
        return Task.FromResult(true);
    }

    /// <summary>Dismisses the chip and puts the full result set back by running the query again — the rows the agent dropped
    /// are gone from the list, so there is nothing to un-hide.</summary>
    [RelayCommand]
    private async Task ClearSearch()
    {
        IsSearchActive    = false;
        SearchMatchCount  = 0;
        CurrentSearchTerm = string.Empty;
        await SearchAsync();
    }

    /// <summary>Declared so the chip's bindings resolve; the page is the result list — see <see cref="HasSearchMatches"/>.</summary>
    [RelayCommand] private void FindNextMatch() { }

    [RelayCommand] private void FindPreviousMatch() { }
}
