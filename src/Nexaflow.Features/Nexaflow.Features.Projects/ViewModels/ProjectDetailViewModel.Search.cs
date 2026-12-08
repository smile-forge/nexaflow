using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Localization;
using Nexaflow.Search;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>
/// The project detail tab as an <see cref="ISearchable"/> page: "?" searches the <b>backlog</b> — each item's title and
/// its markdown detail (<see cref="BacklogRowFilter"/>) — and narrows the board to what matched.
/// <para>
/// The backlog and not the description, because the backlog is the list: it is the thing that grows to eighty items and
/// needs finding things in, where the description is one document already on screen. A search run from the Project
/// Details tab therefore switches to Backlog — answering a question about a list the user cannot see would be worse than
/// not answering it.
/// </para>
/// </summary>
public partial class ProjectDetailViewModel : ISearchable
{
    /// <summary>Index of the Backlog tab — the one "?" searches.</summary>
    private const int BacklogTab = 1;

    private BacklogRowFilter _filter = BacklogRowFilter.None;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveBacklogItemCommand))]
    private bool _isSearchActive;

    [ObservableProperty] private int _searchMatchCount;
    [ObservableProperty] private string _currentSearchTerm = string.Empty;

    /// <summary>Whether the chip should offer previous/next. Always false: this page answers by filtering, so every item
    /// still on the board is a match and stepping has nowhere to go.</summary>
    public bool HasSearchMatches => false;

    // ── ISearchable ───────────────────────────────────────────────────────────

    public string SearchTargetDescription =>
        Backlog.Count == 0
            ? $"the backlog of project '{ProjectName}' (it is currently empty)"
            : $"the {Backlog.Count} backlog item(s) of project '{ProjectName}', by title or detail";

    public Task<SearchOutcome> SearchAsync(SearchRequest request, bool display, CancellationToken ct)
    {
        // Backlog items have titles, not filenames — a glob term has nothing here it could constrain.
        if (request.HasNameOnlyTerms)
            return OnUi(() => Task.FromResult(SearchOutcome.Unsupported(Str.Get("Projects.Search.FilenameFiltersBacklog"))));

        if (!request.TryValidate(out var invalid))
            return OnUi(() => Task.FromResult(SearchOutcome.Unsupported(Str.Format("Projects.Search.InvalidRegexFormat", invalid))));

        if (request.Terms.Count == 0)
            return OnUi(() => Task.FromResult(SearchOutcome.Unsupported(Str.Get("Projects.Search.NothingToSearch"))));

        // Marshalled even when not displaying: Backlog is the bound item list, and the agent reads it from its own thread.
        return OnUi(() => Task.FromResult(RunSearch(request, display)));
    }

    private SearchOutcome RunSearch(SearchRequest request, bool display)
    {
        if (Backlog.Count == 0)
            return SearchOutcome.None(Str.Format("Projects.Search.NoBacklogFormat", ProjectName));

        var matches = Backlog.Where(b => BacklogRowFilter.Matches(request, b.Title, b.Description)).ToList();

        if (display) Apply(BacklogRowFilter.Searched(request), SearchSyntax.Format(request), matches.Count);

        return matches.Count == 0
            ? SearchOutcome.None()
            : SearchOutcome.Found([.. matches.Select(b => ProjectReadouts.BacklogHit(b.Id, b.Title, b.StatusLabel, b.Description))]);
    }

    /// <summary>Narrows the board to exactly the items the agent chose, by id.</summary>
    public Task<bool> ShowResultsAsync(IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        var ids = hits.Select(h => Guid.TryParse(h.Id, out var g) ? g : Guid.Empty)
                      .Where(g => g != Guid.Empty)
                      .ToHashSet();
        if (ids.Count == 0) return Task.FromResult(false);

        return OnUi(() =>
        {
            var kept = Backlog.Count(b => ids.Contains(b.Id));
            if (kept == 0) return Task.FromResult(false);

            Apply(BacklogRowFilter.Pinned(ids),
                  CurrentSearchTerm.Length == 0 ? Str.Format("Projects.Search.SelectedFormat", kept) : CurrentSearchTerm, kept);
            return Task.FromResult(true);
        });
    }

    // ── Applying ──────────────────────────────────────────────────────────────

    private void Apply(BacklogRowFilter filter, string term, int count)
    {
        Narrow(filter);

        CurrentSearchTerm = term;
        SearchMatchCount  = count;
        IsSearchActive    = true;      // a zero-match search is still a result the user should see
        SelectedTabIndex  = BacklogTab;

        // Keep the editor on something still on the board: an item filtered away leaves the right pane editing something
        // the list no longer shows.
        if (SelectedItem is null || !ShownBacklog.Contains(SelectedItem))
            SelectedItem = ShownBacklog.FirstOrDefault();
    }

    [RelayCommand]
    private void ClearSearch()
    {
        if (_filter.NarrowsAnything) Narrow(BacklogRowFilter.None);

        IsSearchActive    = false;
        SearchMatchCount  = 0;
        CurrentSearchTerm = string.Empty;
    }

    /// <summary>Whether the search the board is narrowed by lets <paramref name="item"/> through.</summary>
    private bool IsShown(BacklogItemViewModel item) => _filter.Matches(item.Id, item.Title, item.Description);

    /// <summary>Shows the items <paramref name="filter"/> lets through, keeping the rows already shown so the selection
    /// stays where it is.</summary>
    private void Narrow(BacklogRowFilter filter)
    {
        _filter = filter;
        ShownBacklog.MatchTo<BacklogItemViewModel>([.. Backlog.Where(IsShown)],
                                                   row => row, ReferenceEqualityComparer.Instance, (_, _) => true);
    }

    /// <summary>Declared rather than omitted so the chip's bindings resolve instead of failing silently. A filtering page
    /// has no "next match" — see <see cref="HasSearchMatches"/>.</summary>
    [RelayCommand] private void FindNextMatch() { }

    [RelayCommand] private void FindPreviousMatch() { }

    /// <summary>The shell is optional here (the page runs without one in tests), so a missing one means "already on the
    /// right thread" rather than "can't search".</summary>
    private Task<T> OnUi<T>(Func<Task<T>> work) => _shell?.RunOnUiAsync(work) ?? work();
}
