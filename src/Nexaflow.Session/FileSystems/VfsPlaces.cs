using System.Runtime.CompilerServices;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Common.Shell;

namespace Nexaflow.Session.FileSystems;

/// <summary>
/// A runtime's file system read as places (<see cref="IFilePlaces"/>): its drives and shares, an archive or a disk image browsed as a
/// folder, a mount, and every location — each read through the one file system, so every provider whose places it reaches lists them
/// the same way and adds only what is its own.
/// </summary>
/// <param name="vfs">The runtime's file system.</param>
/// <param name="shell">The runtime's shell: its watch on this disk, and its thread for a location's.</param>
public sealed class VfsPlaces(IVirtualFileSystem vfs, IShellServices shell) : IFilePlaces
{
    public async ValueTask<FilePaneFolder?> OpenFolderAsync(string path, CancellationToken ct)
    {
        if (!await vfs.IsDirectoryAsync(path, ct)) return null;
        var inContainer = vfs.SplitOutermostContainer(path).Inner is not null || await vfs.IsContainerAsync(path, ct);
        return new FilePaneFolder
        {
            Path           = path,
            InContainer    = inContainer,
            CanCreate      = !inContainer,
            NameComparison = vfs.GetNameComparison(path),
            ShowsPosix     = (vfs.GetCapabilities(path) & LocationCapabilities.Permissions) != 0,
        };
    }

    public async IAsyncEnumerable<FilePlaceRow> ListAsync(FilePaneFolder folder, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var listed in vfs.EnumerateAsync(folder.Path, ct))
        {
            FilePlaceRow row;
            try { row = RowOf(listed, folder.Path); }
            catch { continue; } // an entry that cannot be read is left out
            yield return row;
        }
    }

    /// <summary>
    /// A row from one entry of the folder's listing; reads nothing more. Its path extends the folder's as the pane holds it, which
    /// under a mount is the virtual one, so the real place behind a mount never surfaces. Inside an archive a nested archive is
    /// browsable, so it is a folder, its type still naming what it is.
    /// </summary>
    private FilePlaceRow RowOf(LocationEntry listed, string folder)
    {
        var inArchive = listed.Archive is not null;
        var isFolder  = listed.IsDirectory || (inArchive && vfs.IsContainerName(listed.Name));
        var path      = Path.Combine(folder, listed.Name);
        var item = new FilePaneItem
        {
            Name        = listed.Name,
            // A location lists a name as the segment its path holds; its row shows the name its folder has.
            ShownName   = vfs.IsOnLocation(path) ? vfs.GetDisplayName(path) : listed.Name,
            Path        = path,
            IsFolder    = isFolder,
            IsHidden    = listed.IsHidden || listed.IsSystem,
            Size        = isFolder ? 0 : listed.Size,
            Modified    = listed.Modified,
            Created     = listed.Created,
            InContainer = inArchive,
            TypeName    = NativeBinding.FileTypes.NameFor(listed.IsDirectory ? string.Empty : Path.GetExtension(listed.Name), listed.IsDirectory),
            PosixMode   = listed.Mode,
            Owner       = listed.Owner,
            Group       = listed.Group,
            LinkTarget  = listed.SymlinkTarget,
        };
        return new FilePlaceRow(item, listed.Archive?.CompressedSize, listed.CloudState);
    }

    /// <summary>Read off the caller's thread, so a listing awaited page by page does not resume on the shell's thread for each
    /// page.</summary>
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
                        IsHidden  = entry.IsHidden || entry.IsSystem,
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

    public string? ParentOf(string path) => vfs.GetParentPath(path);

    public IReadOnlyList<FilePaneCrumb> CrumbsOf(string path) => [.. vfs.GetBreadcrumbs(path).Select(c => new FilePaneCrumb(c.Label, c.Path))];

    public bool IsWithin(string path, string folder) => PathScope.IsWithin(path, folder, vfs.GetNameComparison(folder));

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

    public string DisplayPathOf(string path) => vfs.GetDisplayPath(path);

    public string DisplayNameOf(string path) => vfs.GetDisplayName(path);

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
}
