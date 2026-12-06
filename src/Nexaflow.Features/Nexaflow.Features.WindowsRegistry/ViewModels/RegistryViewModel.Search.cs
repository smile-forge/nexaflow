using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.WindowsRegistry.Services;
using Nexaflow.Search;
using Nexaflow.Localization;
using Nexaflow.Features.WindowsRegistry.Model;

namespace Nexaflow.Features.WindowsRegistry.ViewModels;

/// <summary>
/// The registry browser as an <see cref="ISearchable"/> page: "?" searches the hive the tab has open —
/// key names, value names and value data — the way regedit's Find does, and the chip steps the tree
/// through the results.
/// <para>
/// A hit is a <b>key</b>, not a value. That is forced by what the page can show: the tree selects a key
/// and the list shows that key's values, so a key is the only thing an id can round-trip into something
/// the user can be taken to. Several matching values in one key therefore collapse to one hit, whose
/// preview names the first — and navigating to it also selects that value row, so the match is on screen
/// and not merely nearby.
/// </para>
/// <para>
/// The scan is bounded and cancellable rather than complete. A walk of HKLM reads millions of values;
/// stopping at a cap and saying so is the honest answer, where a number that quietly meant "the first
/// hundred thousand keys" is not.
/// </para>
/// </summary>
public sealed partial class RegistryViewModel : ISearchable
{
    /// <summary>Keys visited before the walk gives up. Bounds the one operation on this page that can run
    /// for minutes; HKCU fits comfortably, HKLM does not and is told so.</summary>
    private const int KeyVisitCap = 100_000;

    /// <summary>Hits kept. The agent gets a workable set without a tool result the size of a hive.</summary>
    private const int SearchHitCap = 200;

    /// <summary>The keys the search found, which the chip is on, and the value that matched in each.</summary>
    private readonly RegistrySearchHits _searchHits = new();

    [ObservableProperty] private bool _isSearchActive;
    [ObservableProperty] private int _searchMatchCount;
    [ObservableProperty] private bool _isSearchTruncated;
    [ObservableProperty] private string _currentSearchTerm = string.Empty;

    public bool HasSearchMatches => SearchMatchCount > 0;

    /// <summary>"+" when the walk stopped at a cap, so a floor never reads as an exact total.</summary>
    public string SearchCountSuffix => IsSearchTruncated ? "+" : string.Empty;

    partial void OnSearchMatchCountChanged(int value) => OnPropertyChanged(nameof(HasSearchMatches));
    partial void OnIsSearchTruncatedChanged(bool value) => OnPropertyChanged(nameof(SearchCountSuffix));

    // ── ISearchable ───────────────────────────────────────────────────────────

    public string SearchTargetDescription =>
        $"the registry under {SearchBaseLabel} — key names, value names and value data";

    private string SearchBaseLabel => _base.IsHive ? _base.Root.DisplayName : _base.FullPath;

    public async Task<SearchOutcome> SearchAsync(SearchRequest request, bool display, CancellationToken ct)
    {
        // The registry has key names and value names, not filenames — a glob term has nothing to bind to.
        if (request.HasNameOnlyTerms)
            return SearchOutcome.Unsupported(
                "Filename filters don't apply to the registry — search key names, value names or data.");

        if (!request.TryValidate(out var invalid))
            return SearchOutcome.Unsupported($"Invalid regular expression: {invalid}");

        if (request.Terms.Count == 0)
            return SearchOutcome.Unsupported("Nothing to search for.");

        // Snapshot the base on the calling thread: the hive dropdown can move it, and the walk must not
        // read a root that changed underneath it half way down.
        var from = _base;

        var scan = await Task.Run(
            () => RegistrySearchScanner.Scan(from, request, KeyVisitCap, SearchHitCap, ct), ct);

        ct.ThrowIfCancellationRequested();

        var hits = scan.Matches
            .Select(m => new SearchHit(m.Key.FullPath, m.Key.Label, $"{m.Key.FullPath} — {m.Preview}"))
            .ToList();

        if (display)
            await _shell.RunOnUiAsync(() =>
            {
                Apply(scan.Matches, SearchSyntax.Format(request), scan.Truncated);
                return Task.FromResult(true);
            });

        if (hits.Count == 0)
            return scan.Truncated
                ? SearchOutcome.None($"No matches in the first {scan.KeysVisited:N0} keys under "
                                     + $"{SearchBaseLabel} — the scan stopped there. Navigate deeper and search again.")
                : SearchOutcome.None();

        return scan.Truncated
            // Found, not Narrowed: the hits are real, only the total is a floor.
            ? SearchOutcome.Found(hits, hits.Count,
                $"Stopped after {scan.KeysVisited:N0} keys — there may be more matches under {SearchBaseLabel}.")
            : SearchOutcome.Found(hits);
    }

    /// <summary>Narrows the step-through set to the keys the agent chose and navigates to the first.</summary>
    public Task<bool> ShowResultsAsync(IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        RegistryKeyPath[] keys =
        [
            .. hits.Select(h => RegistryKeyPath.TryParse(h.Id, out var key) ? key : (RegistryKeyPath?)null)
                   .OfType<RegistryKeyPath>()
                   .Distinct(),
        ];
        if (keys.Length == 0) return Task.FromResult(false);

        return _shell.RunOnUiAsync(() =>
        {
            _searchHits.Narrow(keys);
            SearchMatchCount  = keys.Length;
            IsSearchTruncated = false;
            IsSearchActive    = true;
            if (CurrentSearchTerm.Length == 0) CurrentSearchTerm = Str.Format("WindowsRegistry.Search.SelectedFormat", keys.Length);
            GoToHit(keys[0]);
            return Task.FromResult(true);
        });
    }

    // ── Applying + stepping ───────────────────────────────────────────────────

    private void Apply(IReadOnlyList<RegistrySearchScanner.KeyMatch> matches, string term, bool truncated)
    {
        _searchHits.Replace(matches.Select(m => (m.Key, m.ValueName)));

        CurrentSearchTerm = term;
        SearchMatchCount  = matches.Count;
        IsSearchTruncated = truncated;
        IsSearchActive    = true;   // true even at zero matches: "no matches for X" is a result to show

        if (_searchHits.Current is { } first) GoToHit(first);
    }

    /// <summary>Navigates the tree to <paramref name="key"/> and selects the value that matched there.</summary>
    private void GoToHit(RegistryKeyPath key)
    {
        GoTo(key);

        if (_searchHits.ValueFor(key) is { } valueName)
            SelectedValue = Values.FirstOrDefault(
                v => string.Equals(v.RawName, valueName, StringComparison.Ordinal));
    }

    [RelayCommand]
    private void FindNextMatch() => Step(+1);

    [RelayCommand]
    private void FindPreviousMatch() => Step(-1);

    private void Step(int delta)
    {
        if (_searchHits.Step(delta) is { } key) GoToHit(key);
    }

    [RelayCommand]
    private void ClearSearch()
    {
        _searchHits.Clear();
        IsSearchActive    = false;
        IsSearchTruncated = false;
        SearchMatchCount  = 0;
        CurrentSearchTerm = string.Empty;
    }
}
