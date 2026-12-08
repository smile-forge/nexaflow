using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Processes.Models;
using Nexaflow.Localization;
using Nexaflow.Search;

namespace Nexaflow.Features.Processes.ViewModels;

/// <summary>
/// The process list as an <see cref="ISearchable"/> page. "?" is the search box the toolbar already has — same five fields
/// (<see cref="ProcessFilter.Fields"/>), same flat list of matches — but run through the shared query parser, so a regex or a
/// quoted phrase means here exactly what it means in a text tab. The box shows the query it was given, so a search the
/// assistant ran is visible and dismissible rather than an unexplained filter.
/// <para>
/// Deliberately not a separate highlight layer: the box IS this page's search, and a second one that filtered differently would
/// leave two answers to "what am I looking at" on screen at once.
/// </para>
/// <para>
/// Every method here marshals through <see cref="IShellServices.RunOnUiAsync{T}"/>, including the non-displaying read: the tree
/// is rebuilt by the refresh tick on the UI thread, and the agent calls in from its own.
/// </para>
/// </summary>
public sealed partial class ProcessesViewModel : ISearchable
{
    // What narrows the list. The box's words, unless a "?" query or the agent set it — then the box shows what that was.
    private ProcessFilter _filter = ProcessFilter.None;
    private bool _suppressFilterReset;

    public string SearchTargetDescription =>
        "the running processes on this machine, by name, PID, company, description or image path";

    public Task<SearchOutcome> SearchAsync(SearchRequest request, bool display, CancellationToken ct)
    {
        // A process image has a path, but a filename glob is a file-browser constraint: applying it to the image path would
        // answer "which processes run from a *.exe" — a question this list doesn't ask.
        if (request.HasNameOnlyTerms)
            return Task.FromResult(SearchOutcome.Unsupported(Str.Get("Processes.Search.NoFilenameFilters")));

        if (!request.TryValidate(out var invalid))
            return Task.FromResult(SearchOutcome.Unsupported(Str.Format("Processes.Search.InvalidRegexFormat", invalid)));

        return _shell.RunOnUiAsync(() => Task.FromResult(RunSearch(request, display)));
    }

    private SearchOutcome RunSearch(SearchRequest request, bool display)
    {
        var query = ProcessFilter.Query(request);
        var matches = _tree.Samples.Where(query.Matches)
                                   .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                                   .ThenBy(s => s.Pid)
                                   .ToList();

        if (display) ApplyFilter(query, SearchSyntax.Format(request));

        return matches.Count == 0 ? SearchOutcome.None() : SearchOutcome.Found(HitsFor(matches));
    }

    /// <summary>Pins the list to exactly the processes the agent chose, by PID.</summary>
    public Task<bool> ShowResultsAsync(IReadOnlyList<SearchHit> hits, CancellationToken ct)
    {
        var pids = hits.Select(h => int.TryParse(h.Id, out var pid) ? pid : -1)
                       .Where(pid => pid >= 0)
                       .ToHashSet();
        if (pids.Count == 0) return Task.FromResult(false);

        return _shell.RunOnUiAsync(() =>
        {
            // A well-formed PID that has since exited is not a result: pinning only those would show an empty list and call
            // it a success.
            var kept = pids.Count(pid => _tree.Find(pid) is not null);
            if (kept == 0) return Task.FromResult(false);

            ApplyFilter(ProcessFilter.Pinned(pids), $"{kept} selected");
            return Task.FromResult(true);
        });
    }

    /// <summary>Installs a filter without letting <see cref="OnFilterTextChanged"/> tear it straight back down — the box's text
    /// and the rule behind it are set together, not one triggering the other.</summary>
    private void ApplyFilter(ProcessFilter filter, string boxText)
    {
        _suppressFilterReset = true;
        _filter = filter;
        FilterText = boxText;
        _suppressFilterReset = false;
        Relay();
    }

    private static IReadOnlyList<SearchHit> HitsFor(IEnumerable<ProcessSample> samples) =>
        samples.Select(s => new SearchHit(
                s.Pid.ToString(),
                $"{s.Name} ({s.Pid})",
                string.Join(" — ", new[] { s.Description, s.Company, s.Path }.Where(t => t.Length > 0))))
            .ToList();
}
