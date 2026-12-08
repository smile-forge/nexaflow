using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Localization;
using Nexaflow.Search;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>
/// The project list as an <see cref="ISearchable"/> page: "?" matches a project's name, its folder name and its
/// description (<see cref="ProjectRowFilter"/>), and narrows the list to what matched.
/// <para>
/// Scoped to the bucket on screen — Projects, Shelf or Archives. The page shows one at a time, so searching the others
/// would report matches the user cannot see; switching bucket drops the search.
/// </para>
/// </summary>
public partial class ProjectsViewModel : ISearchable
{
    private ProjectRowFilter _filter = ProjectRowFilter.None;

    [ObservableProperty] private bool _isSearchActive;
    [ObservableProperty] private int _searchMatchCount;
    [ObservableProperty] private string _currentSearchTerm = string.Empty;

    /// <summary>Whether the chip should offer previous/next. Always false: this page answers by filtering, so every row
    /// still on screen is a match and stepping has nowhere to go.</summary>
    public bool HasSearchMatches => false;

    // ── ISearchable ───────────────────────────────────────────────────────────

    public string SearchTargetDescription =>
        $"the {SelectedBucket} projects, by project name, folder name or description";

    public Task<SearchOutcome> SearchAsync(SearchRequest request, bool display, CancellationToken ct)
    {
        // A project is a folder with a name, not a file — a filename glob has nothing here to constrain.
        if (request.HasNameOnlyTerms)
            return OnUi(() => Task.FromResult(SearchOutcome.Unsupported(Str.Get("Projects.Search.FilenameFiltersList"))));

        if (!request.TryValidate(out var invalid))
            return OnUi(() => Task.FromResult(SearchOutcome.Unsupported(Str.Format("Projects.Search.InvalidRegexFormat", invalid))));

        if (request.Terms.Count == 0)
            return OnUi(() => Task.FromResult(SearchOutcome.Unsupported(Str.Get("Projects.Search.NothingToSearch"))));

        // Marshalled even when not displaying: Projects is the bound row list, and the agent reads it from its own thread.
        return OnUi(() => Task.FromResult(RunSearch(request, display)));
    }

    private SearchOutcome RunSearch(SearchRequest request, bool display)
    {
        if (!IsEnabled)
            return SearchOutcome.None(Str.Get("Projects.Search.FeatureDisabled"));

        var matches = Projects.Where(p => ProjectRowFilter.Matches(request, p.Summary)).ToList();

        if (display) Apply(ProjectRowFilter.Searched(request), SearchSyntax.Format(request), matches.Count);

        return matches.Count == 0
            ? SearchOutcome.None()
            : SearchOutcome.Found([.. matches.Select(p => ProjectReadouts.ProjectHit(p.Summary))]);
    }

    /// <summary>Narrows the list to exactly the projects the agent chose, by folder name.</summary>
    public Task<bool> ShowResultsAsync(IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        var folders = hits.Select(h => h.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (folders.Count == 0) return Task.FromResult(false);

        return OnUi(() =>
        {
            var kept = Projects.Count(p => folders.Contains(p.FolderName));
            if (kept == 0) return Task.FromResult(false);

            Apply(ProjectRowFilter.Pinned(folders),
                  CurrentSearchTerm.Length == 0 ? Str.Format("Projects.Search.SelectedFormat", kept) : CurrentSearchTerm, kept);
            return Task.FromResult(true);
        });
    }

    // ── Applying ──────────────────────────────────────────────────────────────

    private void Apply(ProjectRowFilter filter, string term, int count)
    {
        Narrow(filter);

        CurrentSearchTerm = term;
        SearchMatchCount  = count;
        IsSearchActive    = true;      // a zero-match search is still a result the user should see

        // Keep the summary pane on something that is still on screen: a selection filtered away leaves the pane
        // describing a project the list no longer shows.
        if (SelectedProject is null || !ShownProjects.Contains(SelectedProject))
            SelectedProject = ShownProjects.FirstOrDefault();
    }

    [RelayCommand]
    private void ClearSearch()
    {
        if (_filter.NarrowsAnything) Narrow(ProjectRowFilter.None);

        IsSearchActive    = false;
        SearchMatchCount  = 0;
        CurrentSearchTerm = string.Empty;
    }

    /// <summary>Shows the projects <paramref name="filter"/> lets through, keeping the rows already shown so the
    /// selection stays where it is.</summary>
    private void Narrow(ProjectRowFilter filter)
    {
        _filter = filter;
        ShownProjects.MatchTo<ProjectSummaryItem>([.. Projects.Where(p => filter.Matches(p.Summary))],
                                                  row => row, ReferenceEqualityComparer.Instance, (_, _) => true);
    }

    /// <summary>Declared rather than omitted so the chip's bindings resolve instead of failing silently. A filtering page
    /// has no "next match" — see <see cref="HasSearchMatches"/>.</summary>
    [RelayCommand] private void FindNextMatch() { }

    [RelayCommand] private void FindPreviousMatch() { }

    /// <summary>The shell is optional here (the list runs without one in tests), so a missing one means "already on the
    /// right thread" rather than "can't search".</summary>
    private Task<T> OnUi<T>(Func<Task<T>> work) => _shell?.RunOnUiAsync(work) ?? work();
}
