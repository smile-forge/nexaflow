using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

namespace Nexaflow.Features.WindowsFileSystem.Services;

/// <summary>
/// Filtering / matching layer over the action instances owned by
/// <see cref="FileSystemFeatureRegistry"/>. Purely stateless — discovery and
/// construction live in the registry; this class only decides which actions
/// apply to a given file/folder selection.
/// </summary>
public sealed class FileActionManager
{
    private readonly FileSystemFeatureRegistry _registry;

    /// <summary>Each folder action carried as a file action, made once: the strip knows an action it already shows by the
    /// action itself, and a folder action offered again is the same adapter. Filled from whichever thread filters.</summary>
    private readonly ConditionalWeakTable<IFolderAction, FolderActionAdapter> _adapters = new();

    public FileActionManager(FileSystemFeatureRegistry registry) => _registry = registry;

    // What has been built so far, only ever added to: a snapshot's index names the same action when the filter reads it.
    // PrepareAsync builds what a selection needs before its snapshot is taken.
    private IReadOnlyList<IFileAction>   File   => _registry.BuiltFileActions;
    private IReadOnlyList<IFolderAction> Folder => _registry.BuiltFolderActions;

    /// <summary>
    /// Builds what <paramref name="selected"/> can be offered, loading the features it comes from off the UI thread: the file
    /// actions of the experiences its files map to or, with <paramref name="folders"/>, every folder action — which folder one
    /// takes is for each to say. Call it on the UI thread, before <see cref="SnapshotCanPerform"/>.
    /// </summary>
    public async Task PrepareAsync(IReadOnlyList<FilePaneItem> selected, bool folders)
    {
        if (folders) { await _registry.PrepareFolderActionsAsync(); return; }
        var experiences = await Task.Run(() => ExperiencesOf(selected));
        await _registry.PrepareFileActionsAsync(experiences);
    }

    /// <summary>As <see cref="PrepareAsync"/>, all on the calling thread — for an answer due at once (a menu).</summary>
    public void Prepare(IReadOnlyList<FilePaneItem> selected, bool folders)
    {
        if (folders) _registry.PrepareFolderActions();
        else _registry.PrepareFileActions(ExperiencesOf(selected));
    }

    /// <summary>Every experience the files among <paramref name="selected"/> map to, the optional ones included.</summary>
    private HashSet<string> ExperiencesOf(IReadOnlyList<FilePaneItem> selected)
    {
        var experiences = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        foreach (var entry in selected)
            if (!entry.IsFolder)
                experiences.UnionWith(FileMapManager.Instance.GetExperiencesForFile(FileSubject.Of(Vfs, entry.Path)));
        return experiences;
    }

    /// <summary>
    /// Every kind of new item offered by the "New" picker, aggregated live from every source:
    /// code-defined (discovered, e.g. Folder / Text File), those that ask for options first and can be
    /// made now (e.g. a generated picture), HKCR ShellNew entries (when registry mapping is on), and
    /// user templates. Read each time the picker opens so an Options Save, or a model assigned, is
    /// reflected without rebuilding the tab.
    /// </summary>
    public IReadOnlyList<IFileCreateEntry> GetCreateActions()
    {
var list = new List<IFileCreateEntry>(_registry.FileCreateActions);
list.AddRange(_registry.FileCreateWithOptions.Where(kind => kind.IsOffered));
list.AddRange(ShellNewRegistry.Instance.BuildCreateActions(_registry.Vfs));
list.AddRange(TemplatedCreateRegistry.Instance.BuildCreateActions(_registry.Vfs));
        return list;
    }

    /// <summary>
    /// All experience IDs advertised by the registered file actions.
    /// Passed to <see cref="FileMapManager.RegisterKnownExperiences"/> after construction.
    /// </summary>
    public IReadOnlyList<string> AllExperiences => _registry.AllExperiences;

    /// <summary>The runtime's file system the actions are matched against.</summary>
    public IVirtualFileSystem Vfs => _registry.Vfs;

    // ── Filtering ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Returns the subset of file actions that are applicable to <paramref name="selected"/>.
    /// </summary>
    public IReadOnlyList<IFileAction> GetActionsFor(IReadOnlyList<FilePaneItem> selected)
    {
        Prepare(selected, folders: false);
        var canPerform = SnapshotCanPerform();
        return FilterActions(selected, canPerform.File);
    }

    /// <summary>
    /// Step 1 — must be called on the STA UI thread (OLE clipboard access).
    /// Snapshots <see cref="IFileAction.CanPerformAction"/> and
    /// <see cref="IFolderAction.CanPerformAction"/> for every registered action.
    /// </summary>
    public (bool[] File, bool[] Folder) SnapshotCanPerform()
    {
        var file   = File;
        var folder = Folder;
        var fileArr   = new bool[file.Count];
        var folderArr = new bool[folder.Count];
        for (int i = 0; i < file.Count;   i++) fileArr[i]   = file[i].CanPerformAction;
        for (int i = 0; i < folder.Count; i++) folderArr[i] = folder[i].CanPerformAction;
        return (fileArr, folderArr);
    }

    /// <summary>
    /// Step 2 — safe to call on any thread.
    /// Applies file-action filtering rules using the pre-computed <paramref name="canPerform"/> array.
    /// </summary>
    /// <param name="includeOptional">
    /// When true (default — the action strip), experiences claimed only via
    /// <see cref="FileActions.CriteriaType.OptionalExtension"/> are offered. Pass false for the
    /// right-click menu so a secondary capability (e.g. "As Archive" on a <c>*.docx</c>) is hidden there.
    /// </param>
    public IReadOnlyList<IFileAction> FilterActions(
        IReadOnlyList<FilePaneItem> selected,
        bool[]                         canPerform,
        bool                           includeOptional = true)
    {
        if (selected.Count == 0) return [];

        var file = File;
        bool anyDrives     = selected.Any(e => e.Place is not null);
        bool multipleFiles = selected.Count(e => !e.IsFolder) > 1 || selected.Count > 1;

        // An action that launches the file in another program may need its neighbours — a dependency,
        // a sidecar, an installer payload. Inside an archive only the one file can be produced, so such
        // an action is withheld rather than offered and left to fail confusingly; on a remote location
        // not even that file is on disk. A mount is fine: the whole subtree is on disk behind it.
        bool fullyBacked = selected.All(e =>
            Vfs.GetBacking(e.Path).IsFullyOnDisk());

        // An action that changes files with Windows' own calls is not offered on a location, which changes only through itself.
        bool onLocation = selected.Any(e => Vfs.IsOnLocation(e.Path));

        var filtered = new List<IFileAction>();
        for (int i = 0; i < file.Count; i++)
        {
            if (!canPerform[i]) continue;
            if (!fullyBacked && file[i].RequiresFullyBackedPath) continue;
            if (onLocation && file[i].RequiresLocalFolder) continue;
            if (!HasRequiredCompanions(file[i], selected, _registry.Vfs)) continue;
            if (FileMatches(file[i], selected, anyDrives, multipleFiles, includeOptional))
                filtered.Add(file[i]);
        }
        return filtered;
    }

    /// <summary>The viewer of exactly <paramref name="experienceId"/>, whatever is mapped to it, or null — built, with its feature
    /// loaded, if it was not yet.</summary>
    public IFileAction? ViewerOf(string experienceId)
    {
        _registry.PrepareFileActions(new HashSet<string>(System.StringComparer.OrdinalIgnoreCase) { experienceId });
        return File.FirstOrDefault(action => action.OpensViewer
                                             && string.Equals(action.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// True unless <paramref name="action"/> is about a companion (<see cref="IFileAction.RequiredCompanionSuffix"/>)
    /// that some selected item lacks — a folder, or a file with none beside it. A companion is looked for beside a file on
    /// this disk; a file on a location is not offered an action about one.
    /// </summary>
    [LocalDiskOnly("a companion beside a file the file system resolved to this disk")]
    public static bool HasRequiredCompanions(IFileAction action, IReadOnlyList<FilePaneItem> selected, IVirtualFileSystem vfs) =>
        action.RequiredCompanionSuffix is not { } suffix
        || selected.All(e => !e.IsFolder && FileSubject.Of(vfs, e.Path).LocalFile is { } local
                             && System.IO.File.Exists(local + suffix));

    /// <summary>
    /// Filters folder actions for a folder-only selection. Safe to call on any thread.
    /// Returns <see cref="FolderActionAdapter"/> wrappers so callers can treat the
    /// result uniformly as <see cref="IFileAction"/>.
    /// </summary>
    public IReadOnlyList<IFileAction> FilterFolderActions(
        IReadOnlyList<FilePaneItem> selected,
        bool[]                         canPerform,
        string?                        currentFolderPath = null)
    {
        var folder = Folder;
        bool emptySelection = selected.Count == 0;
        bool anyDrives      = selected.Any(e => e.Place is not null);
        bool multipleItems  = selected.Count > 1;
        // An action that changes folders with Windows' own calls is not offered on a location, which changes only through itself.
        bool onLocation     = emptySelection
            ? currentFolderPath is not null && Vfs.IsOnLocation(currentFolderPath)
            : selected.Any(e => Vfs.IsOnLocation(e.Path));

        var filtered = new List<IFileAction>();
        for (int i = 0; i < folder.Count; i++)
        {
            if (!canPerform[i]) continue;
            var action = folder[i];

            if (emptySelection && !action.AppliesToRoot) continue;
            if (!emptySelection && anyDrives && !action.AppliesToDrives) continue;
            if (multipleItems && !action.SupportsMultipleFiles) continue;
            if (onLocation && action.RequiresLocalFolder) continue;

            if (!emptySelection)
            {
                if (!FolderNameMatches(action, selected)) continue;
                if (!ContentsMatch(action, selected)) continue;
                // Per-path gate (e.g. Unmount only on image-backed drives). Default is true, so unaffected
                // actions cost only one virtual call per selected item.
                if (!selected.All(e => action.AppliesToFolder(e.Path))) continue;
            }
            else
            {
                // Root / current-folder case: honour the action's name & content constraints against
                // the open folder so a restricted action (e.g. the image Slideshow/Album, gated to
                // folders that are ≥30% images) only appears when that folder actually qualifies.
                // Without a folder path the constraint can't be verified, so the action is hidden.
                if (IsConstrained(action) && (string.IsNullOrEmpty(currentFolderPath) || !FolderMatchesPath(action, currentFolderPath)))
                    continue;
                // The open folder answers the per-path gate as a selected one does — a distro's shell only on a distro.
                if (!action.AppliesToFolder(currentFolderPath ?? string.Empty)) continue;
            }

            filtered.Add(_adapters.GetValue(action, static inner => new FolderActionAdapter(inner)));
        }
        return filtered;
    }

    private static bool IsConstrained(IFolderAction action) =>
        action.FolderNameGlob is not "*"
        || action.ContainsFileGlobs is not null
        || action.ContainsFolderGlobs is not null;

    private bool FileMatches(
        IFileAction                    action,
        IReadOnlyList<FilePaneItem> selected,
        bool                           anyDrives,
        bool                           multipleFiles,
        bool                           includeOptional)
    {
        if (multipleFiles && !action.SupportsMultipleFiles) return false;
        if (anyDrives) return false;  // drives use folder actions (IFolderAction.AppliesToDrives)

        // Lookup via FileMapManager reverse index
        var files = selected.Where(e => !e.IsFolder).ToList();
        if (files.Count == 0) return false;

        foreach (var entry in files)
        {
            var experiences = FileMapManager.Instance.GetExperiencesForFile(FileSubject.Of(_registry.Vfs, entry.Path), includeOptional);
            if (!experiences.Contains(action.ExperienceId, System.StringComparer.OrdinalIgnoreCase))
                return false;
        }
        return true;
    }

    private static bool FolderNameMatches(IFolderAction action, IReadOnlyList<FilePaneItem> selected)
    {
        var glob = action.FolderNameGlob;
        if (glob is "*") return true;
        return selected.Where(e => e.IsFolder)
                       .All(e => GlobMatch(e.Name, glob));
    }

    private bool ContentsMatch(IFolderAction action, IReadOnlyList<FilePaneItem> selected)
    {
        foreach (var entry in selected.Where(e => e.IsFolder))
            if (!FolderContentsMatch(action, entry.Path)) return false;
        return true;
    }

    /// <summary>Name + contents check against a single folder path — the open-folder equivalent of
    /// <see cref="FolderNameMatches"/> + <see cref="ContentsMatch"/>.</summary>
    private bool FolderMatchesPath(IFolderAction action, string folderPath)
    {
        var glob = action.FolderNameGlob;
        if (glob is not "*")
        {
            var name = Path.GetFileName(folderPath.TrimEnd(Path.DirectorySeparatorChar,
                                                            Path.AltDirectorySeparatorChar));
            if (!GlobMatch(name, glob)) return false;
        }
        return FolderContentsMatch(action, folderPath);
    }

    private bool FolderContentsMatch(IFolderAction action, string folderPath)
    {
        var fileGlobs   = action.ContainsFileGlobs;
        var folderGlobs = action.ContainsFolderGlobs;
        if (fileGlobs is null && folderGlobs is null) return true;

        int pct = System.Math.Clamp(action.MinimumFileGlobMatchPercentage, 0, 100);

        try
        {
            var (files, dirs) = TopLevelNames(folderPath);

            if (fileGlobs is not null && !FileGlobThresholdMet(files, fileGlobs, pct))
                return false;

            if (folderGlobs is not null && !dirs.Any(d => MatchesAnyGlob(d, folderGlobs)))
                return false;
        }
        catch { return false; }
        return true;
    }

    /// <summary>Top-level file and directory <b>names</b> of a folder — read where it really is when the file system
    /// resolves it to this disk (a mounted one included), or through the file system inside an archive or disk image
    /// on this disk, so folder actions such as "As DICOM" are offered there too. A folder on a location has none to
    /// read here: its actions are matched by name alone.</summary>
    [LocalDiskOnly("a folder the file system resolved to this disk, or an archive on it")]
    private (IReadOnlyList<string> Files, IReadOnlyList<string> Dirs) TopLevelNames(string folderPath)
    {
        var vfs     = _registry.Vfs;
        var backing = vfs.GetBacking(folderPath);
        if (backing is VirtualBacking.Remote) return ([], []);

        if (vfs.ResolveOnDisk(folderPath) is { } real && Directory.Exists(real))
        {
            var files = Directory.GetFiles(real, "*", SearchOption.TopDirectoryOnly)
                                 .Select(Path.GetFileName).OfType<string>().ToList();
            var dirs = Directory.GetDirectories(real, "*", SearchOption.TopDirectoryOnly)
                                .Select(p => Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
                                .OfType<string>().Where(n => n.Length > 0).ToList();
            return (files, dirs);
        }

        var entries = vfs.EnumerateEntries(folderPath);
        return (entries.Where(e => !e.IsDirectory).Select(e => e.Name).ToList(),
                entries.Where(e => e.IsDirectory).Select(e => e.Name).ToList());
    }

    /// <summary>
    /// True when the folder's top-level files clear the glob threshold: at least one match when
    /// <paramref name="pct"/> is 0, otherwise at least <paramref name="pct"/>% of all files. The
    /// percentage path scans the file list once, returning early the moment the required count is
    /// reached or the unscanned remainder can no longer reach it.
    /// </summary>
    private static bool FileGlobThresholdMet(IReadOnlyList<string> fileNames, string[] globs, int pct)
    {
        if (pct <= 0)
            return fileNames.Any(n => MatchesAnyGlob(n, globs));

        int total = fileNames.Count;
        if (total == 0) return false;

        int required = (int)System.Math.Ceiling(total * pct / 100.0);
        int matched  = 0;
        for (int i = 0; i < total; i++)
        {
            if (MatchesAnyGlob(fileNames[i], globs))
            {
                if (++matched >= required) return true;                  // threshold reached
            }
            else if (matched + (total - 1 - i) < required)
            {
                return false;                                            // can no longer be reached
            }
        }
        return matched >= required;
    }

    private static bool MatchesAnyGlob(string name, string[] globs)
    {
        foreach (var pattern in globs)
            if (GlobMatch(name, pattern)) return true;
        return false;
    }

    private static bool GlobMatch(string name, string pattern)
    {
        if (pattern is "*" or "*.*") return true;
        if (pattern.StartsWith("*."))
            return name.EndsWith(pattern[1..], System.StringComparison.OrdinalIgnoreCase);
        return string.Equals(name, pattern, System.StringComparison.OrdinalIgnoreCase);
    }
}
