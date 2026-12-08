using System.Runtime.CompilerServices;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Cloud;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Common.Shell;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.WindowsFileSystem.FileSystems;

/// <summary>
/// This computer's own places, as the runtime's file system reaches them: its drives and shares, an archive or a disk image
/// browsed as a folder, a mount, and any location no feature answers for itself. It owns every path nothing else does.
/// <para>
/// A folder is listed from the file system's one listing — name, size, times, flags and, in a synced folder, each file's cloud
/// state in one pass — with the companions the features declare held back and badged on their files. It is kept up with by
/// the shell's own watch where it is on this disk, through its location where it is not. A file opens as a double-click in
/// the browser opens it; Windows is handed the file itself, or a copy where it is inside an archive; a delete goes to the
/// Recycle Bin where it can.
/// </para>
/// </summary>
public sealed class WindowsFileSystemProvider(IShellServices shell, IVirtualFileSystem vfs, FileSystemFeatureRegistry registry,
                                              FileCompanions companions) : IFileSystemProvider
{
    /// <summary>The cloud Status column's key: what a file's listing said of its sync state, drawn by the column's template.</summary>
    public const string CloudField = "WindowsFileSystem.Cloud";

    /// <summary>The facet and column of what an entry inside an archive is packed down to.</summary>
    public const string PackedField = "WindowsFileSystem.Packed";

    /// <summary>The facet and column of the room packing an archive's entry saved.</summary>
    public const string RatioField = "WindowsFileSystem.Ratio";

    public string Id => "windows";

    /// <summary>The lowest: this computer answers for whatever no other provider owns.</summary>
    public int Order => 0;

    public bool Owns(string path) => true;

    /// <summary>What is wholly on this disk — a mount where it really is among it — and on no location; never the inside of an archive.</summary>
    public bool IsOnThisComputer(string path) => vfs.GetBacking(path).IsFullyOnDisk() && !vfs.IsOnLocation(path);

    /// <summary>
    /// A folder, an archive browsable as one, or a place inside one — asked of the file system, a round trip on a location —
    /// with what holds there: how names are told apart, whether its rows carry POSIX permissions, and whether it lies in a
    /// folder a cloud sync provider keeps, so its rows show where each file stands with the cloud.
    /// </summary>
    public async ValueTask<FilePaneFolder?> OpenFolderAsync(string path, CancellationToken ct)
    {
        if (!await vfs.IsDirectoryAsync(path, ct)) return null;
        var inContainer = vfs.SplitOutermostContainer(path).Inner is not null || await vfs.IsContainerAsync(path, ct);

        // Only a folder on this machine can be in a sync root; finding out reads the disk, so it is asked off the caller's thread.
        var inSyncRoot = !inContainer && await Task.Run(() => vfs.ResolveOnDisk(path) is { } real && CloudPlaceholders.IsInSyncRoot(real), ct);

        return new FilePaneFolder
        {
            Path           = path,
            InContainer    = inContainer,
            CanCreate      = !inContainer,
            NameComparison = vfs.GetNameComparison(path),
            ShowsPosix     = (vfs.GetCapabilities(path) & LocationCapabilities.Permissions) != 0,
            Fields         = inSyncRoot ? [new FilePaneField(CloudField, Str.Get("WindowsFileSystem.Columns.Status"), 56)]
                           : inContainer ? ArchiveFields
                           : [],
        };
    }

    /// <summary>What a folder inside an archive adds after the pane's own columns: what each entry is packed down to, and the room
    /// that saved.</summary>
    private static IReadOnlyList<FilePaneField> ArchiveFields =>
    [
        new(PackedField, Str.Get("WindowsFileSystem.Columns.Packed"), 90, Sortable: true, FilePaneFieldPlace.Trailing),
        new(RatioField, Str.Get("WindowsFileSystem.Columns.Ratio"), 64, Sortable: true, FilePaneFieldPlace.Trailing),
    ];

    /// <summary>
    /// The folder's rows, read from the file system's one listing. A companion can be read before its file, so each is held back
    /// until the folder is read through: those whose file is here badge it and are dropped, the rest — orphans — are listed as the
    /// ordinary files they are. A listing that stops part way throws there, after what was read.
    /// </summary>
    public async IAsyncEnumerable<FilePaneItem> ListAsync(FilePaneFolder folder, FilePaneRead read, [EnumeratorCancellation] CancellationToken ct)
    {
        var held       = companions.Listing();
        var cloudState = folder.Fields.Any(f => f.Key == CloudField);

        await foreach (var listed in vfs.EnumerateAsync(folder.Path, ct))
        {
            FilePaneItem row;
            try { row = ItemOf(listed, folder.Path, cloudState); }
            catch { continue; } // an entry that cannot be read is left out

            if (held.Hold(row)) continue;
            yield return row;
        }

        var (orphans, badges) = held.Finish();
        foreach (var orphan in orphans) yield return orphan;
        // The badges land on rows already handed over, which the pane may be showing: they are set on its thread.
        if (badges.Count > 0)
            await shell.RunOnUiAsync(() => { foreach (var (row, mark) in badges) row.Mark = mark; });
    }

    /// <summary>
    /// A row from one entry of the folder's listing; reads nothing more. Its path extends the folder's as the pane holds it,
    /// which under a mount is the virtual one, so the real place behind a mount never surfaces. Inside an archive a nested
    /// archive is browsable, so it is a folder, its type still naming what it is.
    /// </summary>
    private FilePaneItem ItemOf(LocationEntry listed, string folder, bool cloudState)
    {
        var inArchive = listed.Archive is not null;
        var isFolder  = listed.IsDirectory || (inArchive && vfs.IsContainerName(listed.Name));
        var path      = Path.Combine(folder, listed.Name);
        return new FilePaneItem
        {
            Name        = listed.Name,
            // A location lists a name as the segment its path holds; its row shows the name its folder has.
            ShownName   = vfs.IsOnLocation(path) ? vfs.GetDisplayName(path) : listed.Name,
            Path        = path,
            IsFolder    = isFolder,
            Size        = isFolder ? 0 : listed.Size,
            Modified    = listed.Modified,
            InContainer = inArchive,
            TypeName    = ShellFileTypes.NameFor(listed.IsDirectory ? string.Empty : Path.GetExtension(listed.Name), listed.IsDirectory),
            PosixMode   = listed.Mode,
            Owner       = listed.Owner,
            Group       = listed.Group,
            LinkTarget  = listed.SymlinkTarget,
            Facets      = cloudState ? new Dictionary<string, object?> { [CloudField] = listed.CloudState }
                        : listed.Archive is { } packed && !isFolder ? ArchiveFacets(listed.Size, packed.CompressedSize)
                        : FilePaneItem.NoFacets,
        };
    }

    /// <summary>An archive's file: what it is packed down to, and — where it holds anything — the room that saved.</summary>
    private static Dictionary<string, object?> ArchiveFacets(long size, long packed) => new()
    {
        [PackedField] = new FilePaneMeasure(packed, SizeFormatter.FormatBytes(packed)),
        [RatioField]  = size > 0 && (1 - (double)packed / size) * 100 is var saved
                            ? new FilePaneMeasure(saved, Str.Format("WindowsFileSystem.Columns.RatioFormat", saved))
                            : null,
    };

    /// <summary>The folders directly inside <paramref name="path"/>, as the tree shows them: on disk, under a mount or on a
    /// location — never an archive's insides, which browse in the list. Read off the caller's thread, so a listing awaited page
    /// by page does not resume on the shell's thread for each page.</summary>
    public Task<IReadOnlyList<FilePaneItem>> ChildFoldersAsync(string path, CancellationToken ct)
        => Task.Run<IReadOnlyList<FilePaneItem>>(async () =>
        {
            if (vfs.GetBacking(path) is VirtualBacking.Materialized) return [];
            var folders = new List<FilePaneItem>();
            try
            {
                await foreach (var entry in vfs.EnumerateAsync(path, ct))
                {
                    if (!entry.IsDirectory) continue;
                    var child = Path.Combine(path, entry.Name);
                    folders.Add(new FilePaneItem
                    {
                        Name      = entry.Name,
                        ShownName = vfs.IsOnLocation(child) ? vfs.GetDisplayName(child) : entry.Name,
                        Path      = child,
                        IsFolder  = true,
                    });
                }
            }
            catch (IOException) { return []; }
            catch (UnauthorizedAccessException) { return []; }
            var names = StringComparer.FromComparison(vfs.GetNameComparison(path));
            folders.Sort((a, b) => names.Compare(a.ShownName, b.ShownName));
            return folders;
        }, CancellationToken.None);

    public async ValueTask<bool> HasChildFoldersAsync(string path, CancellationToken ct) => await vfs.HasChildFoldersAsync(path, ct);

    /// <summary>Through the file system, not the disk's own parent: inside a mount the chain runs up to the mount's root, never out
    /// into the real folder the mount maps onto.</summary>
    public string? ParentOf(string path) => vfs.GetParentPath(path);

    public IReadOnlyList<FilePaneCrumb> CrumbsOf(string path) => [.. vfs.GetBreadcrumbs(path).Select(c => new FilePaneCrumb(c.Label, c.Path))];

    public bool IsWithin(string path, string folder) => PathScope.IsWithin(path, folder, vfs.GetNameComparison(folder));

    /// <summary>
    /// A folder fully on this disk — a mounted one where it really is — is watched by the shell, which names what changed; one on
    /// a location through the location, where it can be, which says only that something did. An archive is a file: nothing
    /// watches inside it.
    /// </summary>
    public IDisposable? Watch(FilePaneFolder folder, Action<FilePaneChange> changed)
    {
        if (folder.InContainer) return null;
        var path = folder.Path;

        if (!vfs.GetBacking(path).IsFullyOnDisk() || vfs.IsOnLocation(path)) return new LocationWatch(vfs, shell, path, changed);
        if (vfs.TryResolveReal(path) is not { } real) return null;

        var names = StringComparer.FromComparison(folder.NameComparison);
        return shell.WatchFolder(real, change => changed(new FilePaneChange(
            change.Items.Select(item => Path.Combine(path, Path.GetFileName(item))).ToHashSet(names), change.Whole)));
    }

    /// <summary>A location's watch, set up as it can be — a round trip — and let go of with the pane's, whichever comes first.</summary>
    private sealed class LocationWatch : IDisposable
    {
        private ILocationWatch? _watch;
        private bool _disposed;

        public LocationWatch(IVirtualFileSystem vfs, IShellServices shell, string path, Action<FilePaneChange> changed)
            => _ = StartAsync(vfs, shell, path, changed);

        private async Task StartAsync(IVirtualFileSystem vfs, IShellServices shell, string path, Action<FilePaneChange> changed)
        {
            ILocationWatch? watch;
            try { watch = await vfs.WatchChangesAsync(path, recursive: false); }
            catch (IOException) { return; }
            if (watch is null) return;
            if (_disposed) { watch.Dispose(); return; }

            // The location reports from its own thread; the pane hears of it on its own.
            watch.Changed += _ => shell.RunOnUiAsync(() => changed(FilePaneChange.All));
            _watch = watch;
        }

        public void Dispose()
        {
            _disposed = true;
            _watch?.Dispose();
            _watch = null;
        }
    }

    /// <summary>A real archive expands in place — it is browsed into; anything else, a document that merely happens to be a
    /// container (.docx, .eml) among it, opens with its default action, the /archive mapping deciding.</summary>
    public async ValueTask<FilePaneOpening> OpenAsync(FilePaneItem item, CancellationToken ct)
    {
        var path = item.Path;
        var expandable = await vfs.IsContainerAsync(path, ct) || (vfs.IsContainerName(Path.GetFileName(path)) && await vfs.ExistsAsync(path, ct));
        if (expandable && DefaultFileOpener.ExpandsInPlace(path)) return new FilePaneOpening.Browse(path);
        return new FilePaneOpening.Opened(ChangedPlace: await Opener.OpenAsync(path));
    }

    private DefaultFileOpener Opener => field ??= new DefaultFileOpener(registry);

    public string AddressOf(string path, FileAddress use) => use switch
    {
        FileAddress.ForShell => vfs.TryResolveReal(path) ?? path,
        _                    => vfs.GetDisplayPath(path),
    };

    public async ValueTask<string?> HandOverAsync(string path, CancellationToken ct) => await new ShellPath(vfs).RealizeAsync(path, ct);

    public FileTransferTerms TransferTerms(string path, FileTransferEnd end, IFileSystemProvider other) => FileTransferTerms.Plain;

    /// <summary>Only what is fully on this disk goes to the Recycle Bin; a location's files are deleted for good, through it.</summary>
    public bool CanRecycle(string path) => vfs.GetBacking(path).IsFullyOnDisk() && !vfs.IsOnLocation(path);

    public string? NameRefusal(string folder, string name)
        => name.Trim().Length == 0 || vfs.CanName(folder, name.Trim()) ? null : Str.Format("WindowsFileSystem.Rename.CannotNameFormat", name.Trim());

    /// <summary>
    /// A place on this computer — a folder or file on a drive or a share, an entry in an archive, a mounted image's — as a person
    /// names it: the whole path as its parts joined by <c>\</c>, so the shell can shorten it from the middle (<c>D:\…\temp</c>),
    /// or the place's own name; copied and shown on hover whole.
    /// </summary>
    public void DescribePlace(PlaceContent place, BreadcrumbDisplay display)
    {
        if (place.Path.Length == 0) return;

        var whole = vfs.GetDisplayPath(place.Path);
        display.CopyText = whole;
        display.ToolTip  = whole;

        switch (place.Naming)
        {
            case PlaceNaming.WholePath:
                // The root as the file system labels it (D:, \\server\share, a mounted image's name), then each folder.
                var trail = vfs.GetBreadcrumbs(place.Path);
                display.Parts     = trail.Count > 1 ? [.. trail.Select(t => t.Label)] : [whole];
                display.Separator = "\\";
                break;
            case PlaceNaming.OwnName:
                display.Parts     = [vfs.GetDisplayName(place.Path)];
                display.Separator = string.Empty;
                break;
        }
    }
}
