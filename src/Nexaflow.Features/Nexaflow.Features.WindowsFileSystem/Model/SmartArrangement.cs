using System.Collections.Concurrent;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.FilePane;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.Model;

/// <summary>
/// The browser's Smart view: a place's rows arranged by what the reader is likely to want, the way its kind of place
/// (<see cref="PlaceProfiler"/>) is browsed, and files named alike stacked within each heading (<see cref="FilePaneStacks"/>).
/// <list type="bullet">
/// <item>The reader's own places: Today, Yesterday, Last week, Last month — newest first, folders and files together — then
/// Older, folders first by name.</item>
/// <item>A project: Changed this week, then its folders and files, then what builds made (bin, obj, node_modules…), shut.</item>
/// <item>A system place: Changed today, then its folders and files as Explorer lists them, then the files nothing here opens and
/// the reader never has, shut.</item>
/// </list>
/// A row's time is when it was touched: the latest of its change, its arrival here (a download keeps its old Modified) and the
/// reader's last opening of it or going into it (<see cref="BrowsingHistory"/>). Litter — Thumbs.db, desktop.ini, ~$ lock files,
/// .tmp — is put away under Other files, shut, everywhere, as is what each kind of place expects the reader to want least: in
/// their own places, files older than a month that nothing here opens and whose type they never have; in the system's, files
/// nothing here opens.
/// </summary>
/// <param name="holdsRepository">Whether a folder holds a repository (a .git) — asked without waiting on it, since a share or a
/// distro may be slow to say; a place is arranged again when one is found.</param>
/// <param name="onUi">Runs what it is handed on the UI thread, where <see cref="Changed"/> is raised.</param>
public sealed class SmartArrangement(BrowsingHistory history, PlaceRoots roots, Func<string, bool> hasViewer,
                                     Func<string, CancellationToken, ValueTask<bool>> holdsRepository, Func<Action, Task> onUi,
                                     TimeProvider clock) : IFilePaneArrangement
{
    private static readonly HashSet<string> LitterNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Thumbs.db", "ehthumbs.db", "desktop.ini", ".DS_Store",
    };

    private static readonly HashSet<string> LitterExtensions = new(StringComparer.OrdinalIgnoreCase) { ".tmp", ".temp" };

    /// <summary>Folders a build or a package manager fills, which a project's reader rarely browses.</summary>
    private static readonly HashSet<string> BuildOutputs = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", "node_modules", ".vs", ".idea", "__pycache__", ".pytest_cache", ".mypy_cache", ".gradle", "target", "dist",
        "build", "out", "packages", "TestResults", ".next", ".cache", ".parcel-cache", "coverage",
    };

    private readonly ConcurrentDictionary<string, bool> _viewers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _repositories = new(StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    public IReadOnlyList<FilePaneArrangedGroup> Arrange(FilePaneArrangeRequest request)
    {
        var place = new Place(request.Rows, history.Recall(), clock.GetLocalNow().Date, HasViewer);
        var groups = PlaceProfiler.Profile(request.Folder, request.Rows, roots, IsRepository) switch
        {
            PlaceProfile.System  => place.AsSystem(),
            PlaceProfile.Project => place.AsProject(),
            _                    => place.AsPersonal(),
        };
        return [.. groups.Where(group => group.Rows.Count > 0).Select(group => group with { Rows = FilePaneStacks.Gather(group.Rows, group.Key) })];
    }

    private bool HasViewer(string extension) => extension.Length > 0 && _viewers.GetOrAdd(extension, hasViewer);

    /// <summary>
    /// Whether <paramref name="folder"/> holds a repository, as far as is known now: a folder not looked at yet is not one until
    /// the look, made without waiting, finds one — and then the place is arranged again.
    /// </summary>
    private bool IsRepository(string folder)
    {
        if (_repositories.TryGetValue(folder, out var known)) return known;
        if (_repositories.TryAdd(folder, false)) _ = LookForRepositoryAsync(folder);
        return _repositories.TryGetValue(folder, out var found) && found;   // a look that answered at once counts at once
    }

    private async Task LookForRepositoryAsync(string folder)
    {
        bool holds;
        try { holds = await holdsRepository(folder, CancellationToken.None); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { holds = false; }
        if (!holds) return;
        _repositories[folder] = true;
        await onUi(() => Changed?.Invoke());
    }

    /// <summary>One place's rows, as one arranging reads them.</summary>
    private sealed class Place(IReadOnlyList<FilePaneItem> rows, BrowsingRecall recall, DateTime today, Func<string, bool> hasViewer)
    {
        public IEnumerable<FilePaneArrangedGroup> AsPersonal()
        {
            List<FilePaneItem> todays = [], yesterdays = [], lastWeeks = [], lastMonths = [], older = [], others = [];
            foreach (var row in rows)
            {
                if (IsLitter(row)) { others.Add(row); continue; }
                var (list, recent) = DaysAgo(row) switch
                {
                    <= 0  => (todays, true),
                    1     => (yesterdays, true),
                    <= 7  => (lastWeeks, true),
                    <= 31 => (lastMonths, true),
                    _     => (row.IsFolder || IsLikely(row) ? older : others, false),
                };
                list.Add(row);
            }
            yield return Group("today", "WindowsFileSystem.Smart.Today", Newest(todays));
            yield return Group("yesterday", "WindowsFileSystem.Smart.Yesterday", Newest(yesterdays));
            yield return Group("lastweek", "WindowsFileSystem.Smart.LastWeek", Newest(lastWeeks));
            yield return Group("lastmonth", "WindowsFileSystem.Smart.LastMonth", Newest(lastMonths));
            yield return Group("older", "WindowsFileSystem.Smart.Older", FoldersFirst(older));
            yield return Group("others", "WindowsFileSystem.Smart.OtherFiles", FoldersFirst(others), shut: true);
        }

        public IEnumerable<FilePaneArrangedGroup> AsProject()
        {
            List<FilePaneItem> thisWeeks = [], rest = [], built = [], others = [];
            foreach (var row in rows)
            {
                if (IsLitter(row)) others.Add(row);
                else if (row.IsFolder && BuildOutputs.Contains(row.Name)) built.Add(row);
                else if (DaysAgo(row) <= 7) thisWeeks.Add(row);
                else rest.Add(row);
            }
            yield return Group("thisweek", "WindowsFileSystem.Smart.ChangedThisWeek", Newest(thisWeeks));
            yield return Group("rest", "WindowsFileSystem.Smart.FoldersAndFiles", FoldersFirst(rest));
            yield return Group("built", "WindowsFileSystem.Smart.MadeByBuilds", FoldersFirst(built), shut: true);
            yield return Group("others", "WindowsFileSystem.Smart.OtherFiles", FoldersFirst(others), shut: true);
        }

        public IEnumerable<FilePaneArrangedGroup> AsSystem()
        {
            List<FilePaneItem> todays = [], rest = [], others = [];
            foreach (var row in rows)
            {
                if (IsLitter(row)) others.Add(row);
                else if (DaysAgo(row) <= 0) todays.Add(row);
                else if (row.IsFolder || IsLikely(row)) rest.Add(row);
                else others.Add(row);
            }
            yield return Group("today", "WindowsFileSystem.Smart.ChangedToday", Newest(todays));
            yield return Group("rest", "WindowsFileSystem.Smart.FoldersAndFiles", FoldersFirst(rest));
            yield return Group("others", "WindowsFileSystem.Smart.OtherFiles", FoldersFirst(others), shut: true);
        }

        /// <summary>When the row was last touched: changed, arrived here, or opened or gone into by the reader.</summary>
        private DateTime Touched(FilePaneItem row)
        {
            var at = row.Modified;
            if (row.Created is { } created && created > at) at = created;
            if (recall.TouchedAt(row.Path) is { } opened && opened > at) at = opened;
            return at;
        }

        private int DaysAgo(FilePaneItem row) => (today - Touched(row).Date).Days;

        /// <summary>A file the reader may want: one they opened, of a type they open, or one something here opens.</summary>
        private bool IsLikely(FilePaneItem row)
        {
            var extension = Path.GetExtension(row.Name);
            return recall.TouchedAt(row.Path) is not null || recall.TimesOpened(extension) > 0 || hasViewer(extension);
        }

        private static bool IsLitter(FilePaneItem row)
            => !row.IsFolder && (LitterNames.Contains(row.Name) || row.Name.StartsWith("~$", StringComparison.Ordinal)
                                 || LitterExtensions.Contains(Path.GetExtension(row.Name)));

        private List<FilePaneItem> Newest(List<FilePaneItem> list)
            => [.. list.OrderByDescending(Touched).ThenBy(row => row.Name, Comparer<string>.Create(FilePaneStacks.CompareNatural))];

        private static List<FilePaneItem> FoldersFirst(List<FilePaneItem> list)
            => [.. list.OrderBy(row => !row.IsFolder).ThenBy(row => row.Name, Comparer<string>.Create(FilePaneStacks.CompareNatural))];

        private static FilePaneArrangedGroup Group(string key, string heading, IReadOnlyList<FilePaneItem> list, bool shut = false)
            => new(key, Str.Get(heading), list, shut);
    }
}
