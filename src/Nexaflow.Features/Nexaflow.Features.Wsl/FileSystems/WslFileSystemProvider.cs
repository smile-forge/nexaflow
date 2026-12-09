using System.Runtime.CompilerServices;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl.FileSystems;

/// <summary>
/// A WSL distro's files, as the runtime's file system reaches them: every place in a distro the runtime has mounted as a location. It
/// reads them as the runtime reads every place (<see cref="IFilePlaces"/>), and says what they mean beside this computer's own:
/// <list type="bullet">
/// <item>they are on this computer — Windows reaches each by the distro's <c>\\wsl.localhost</c> share, which is what a program, a drag
/// out of the app and a picker for this computer's files are handed;</item>
/// <item>a place reads as Linux names it — <c>wsl://Ubuntu/home/adam</c> — and a shell in the distro is given its Linux path,
/// <c>/home/adam</c>;</item>
/// <item>a file opens as any file does, and a delete is for good: a distro keeps no Recycle Bin.</item>
/// </list>
/// </summary>
public sealed class WslFileSystemProvider(IShellServices shell, IVirtualFileSystem vfs, ILocationDirectory locations, IFileOpener? opener = null)
    : IFileSystemProvider
{
    public string Id => "wsl";

    /// <summary>Above this computer's own places, which own whatever nothing else does.</summary>
    public int Order => 10;

    public bool Owns(string path) => DistroPlaces.Holds(locations, path);

    private IFilePlaces Places => shell.FileSystems.Places;

    /// <summary>Always: Windows reaches a distro's files by its share.</summary>
    public bool IsOnThisComputer(string path) => true;

    public ValueTask<FilePaneFolder?> OpenFolderAsync(string path, CancellationToken ct) => Places.OpenFolderAsync(path, ct);

    public async IAsyncEnumerable<FilePaneItem> ListAsync(FilePaneFolder folder, FilePaneRead read, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var listed in Places.ListAsync(folder, ct)) yield return listed.Item;
    }

    public Task<IReadOnlyList<FilePaneItem>> ChildFoldersAsync(string path, CancellationToken ct) => Places.ChildFoldersAsync(path, ct);

    public ValueTask<bool> HasChildFoldersAsync(string path, CancellationToken ct) => Places.HasChildFoldersAsync(path, ct);

    public string? ParentOf(string path) => Places.ParentOf(path);

    public IReadOnlyList<FilePaneCrumb> CrumbsOf(string path) => Places.CrumbsOf(path);

    public bool IsWithin(string path, string folder) => Places.IsWithin(path, folder);

    /// <summary>The distro's helper says what changes inside Linux, which its location passes on.</summary>
    public IDisposable? Watch(FilePaneFolder folder, Action<FilePaneChange> changed) => Places.Watch(folder, changed);

    public ValueTask<FilePaneOpening> OpenAsync(FilePaneItem item, CancellationToken ct)
        => opener?.OpenAsync(item.Path, ct)
           ?? ValueTask.FromResult<FilePaneOpening>(new FilePaneOpening.Failed(Str.Format("Wsl.Open.NothingOpensFormat", item.Name)));

    /// <summary>The distro's address for people and Copy path (<c>wsl://Ubuntu/home/adam</c>); its Linux path for a shell in it.</summary>
    public string AddressOf(string path, FileAddress use)
    {
        var address = vfs.GetDisplayPath(path);
        return use == FileAddress.ForShell && LocationPath.TryParseDisplayForm(address, out var parts) ? parts.Path : address;
    }

    /// <summary>The file's place on the distro's share; a copy fetched here only where the share names none.</summary>
    public async ValueTask<string?> HandOverAsync(string path, CancellationToken ct)
    {
        if (vfs.TryResolveReal(path) is { } share) return share;
        if (await vfs.GetEntryAsync(path, ct) is not { IsDirectory: false }) return null;
        return await vfs.MaterializeFileAsync(path, ct);
    }

    public FileTransferTerms TransferTerms(string path, FileTransferEnd end, IFileSystemProvider other) => FileTransferTerms.Plain;

    public bool CanRecycle(string path) => false;

    public string? NameRefusal(string folder, string name)
        => name.Trim().Length == 0 || vfs.CanName(folder, name.Trim()) ? null : Str.Format("Wsl.Rename.CannotNameFormat", name.Trim());

    /// <summary>A place in a distro as Linux names it: its address leading (<c>wsl://Ubuntu</c>), then each folder by its Linux name,
    /// joined by <c>/</c>; or the place's own name. Copied and shown on hover as the whole address.</summary>
    public void DescribePlace(PlaceContent place, BreadcrumbDisplay display)
    {
        if (place.Path.Length == 0) return;

        var address = vfs.GetDisplayPath(place.Path);
        display.CopyText = address;
        display.ToolTip  = address;

        switch (place.Naming)
        {
            case PlaceNaming.WholePath:
                var trail = vfs.GetBreadcrumbs(place.Path);
                display.Parts = trail.Count > 1
                    ? [vfs.GetDisplayPath(trail[0].Path).TrimEnd('/'), .. trail.Skip(1).Select(t => t.Label)]
                    : [address];
                display.Separator = "/";
                break;
            case PlaceNaming.OwnName:
                display.Parts     = [vfs.GetDisplayName(place.Path)];
                display.Separator = string.Empty;
                break;
        }
    }
}
