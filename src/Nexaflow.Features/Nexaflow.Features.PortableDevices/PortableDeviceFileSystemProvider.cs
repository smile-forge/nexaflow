using System.Runtime.CompilerServices;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Devices = Nexaflow.IO.Common.Hardware.PortableDevices;
using Nexaflow.Localization;

namespace Nexaflow.Features.PortableDevices;

/// <summary>
/// A phone's or a camera's files, as the runtime's file system reaches them: every place on a portable device's location
/// (<c>::wpd-…</c>, which the portable-device backend mounts for each device plugged in). It reads them as the runtime reads every
/// place (<see cref="IFilePlaces"/>), and says what they mean to the rest of the app:
/// <list type="bullet">
/// <item>they are not on this computer — no Windows call reaches them, so a program that needs one is handed a copy, and a picker
/// for this computer's files does not offer them;</item>
/// <item>a place reads as the device names it — <c>Galaxy S21\Internal storage\DCIM</c> — in the address bar, a tooltip and Copy path;</item>
/// <item>a copy to or from one reads every file back and checks it, as on any removable media: a device can accept bytes and keep others;</item>
/// <item>a delete is for good, since a device keeps no Recycle Bin.</item>
/// </list>
/// </summary>
public sealed class PortableDeviceFileSystemProvider(IShellServices shell, IVirtualFileSystem vfs, IFileOpener? opener = null) : IFileSystemProvider
{
    /// <summary>What every path on a portable device's location starts with.</summary>
    private static readonly string OwnedPrefix = VirtualMount.Prefix + Devices.LocationKind + "-";

    public string Id => "phone";

    /// <summary>Above this computer's own places, which own whatever nothing else does.</summary>
    public int Order => 10;

    public bool Owns(string path) => path.StartsWith(OwnedPrefix, StringComparison.OrdinalIgnoreCase);

    private IFilePlaces Places => shell.FileSystems.Places;

    /// <summary>Never: Windows reaches nothing on a device by a path.</summary>
    public bool IsOnThisComputer(string path) => false;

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

    /// <summary>The device says when anything on it changes, which its location passes on.</summary>
    public IDisposable? Watch(FilePaneFolder folder, Action<FilePaneChange> changed) => Places.Watch(folder, changed);

    /// <summary>A file opens as the app opens any file (<see cref="IFileOpener"/>) — an archive browsed into, anything else in its viewer
    /// or by its default action on a copy fetched to this computer.</summary>
    public ValueTask<FilePaneOpening> OpenAsync(FilePaneItem item, CancellationToken ct)
        => opener?.OpenAsync(item.Path, ct)
           ?? ValueTask.FromResult<FilePaneOpening>(new FilePaneOpening.Failed(Str.Format("PortableDevices.Open.NothingOpensFormat", item.Name)));

    /// <summary>As the device names the place, for every use: the device, its storage, then each folder, joined by <c>\</c>. A device
    /// has no shell to hand a path to.</summary>
    public string AddressOf(string path, FileAddress use) => string.Join("\\", Places.CrumbsOf(path).Select(crumb => crumb.Label));

    /// <summary>A file is fetched to this computer, and that copy handed over; a folder cannot be.</summary>
    public async ValueTask<string?> HandOverAsync(string path, CancellationToken ct)
    {
        if (await vfs.GetEntryAsync(path, ct) is not { IsDirectory: false }) return null;
        return await vfs.MaterializeFileAsync(path, ct);
    }

    /// <summary>Every file copied to or from a device is read back and checked: it can accept bytes and keep different ones.</summary>
    public FileTransferTerms TransferTerms(string path, FileTransferEnd end, IFileSystemProvider other) => new(Verify: true);

    public bool CanRecycle(string path) => false;

    public string? NameRefusal(string folder, string name)
        => name.Trim().Length == 0 || vfs.CanName(folder, name.Trim()) ? null : Str.Format("PortableDevices.Rename.CannotNameFormat", name.Trim());

    /// <summary>A place on a device as the device names it: its parts — the device, its storage, each folder — joined by <c>\</c>, or
    /// the place's own name; copied and shown on hover whole.</summary>
    public void DescribePlace(PlaceContent place, BreadcrumbDisplay display)
    {
        if (place.Path.Length == 0) return;

        var parts = Places.CrumbsOf(place.Path).Select(crumb => crumb.Label).ToArray();
        var whole = string.Join("\\", parts);
        display.CopyText = whole;
        display.ToolTip  = whole;

        switch (place.Naming)
        {
            case PlaceNaming.WholePath:
                display.Parts     = parts.Length > 0 ? parts : [whole];
                display.Separator = "\\";
                break;
            case PlaceNaming.OwnName:
                display.Parts     = [Places.DisplayNameOf(place.Path)];
                display.Separator = string.Empty;
                break;
        }
    }
}
