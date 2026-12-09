using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.WindowsFileSystem.FileSystems;

/// <summary>
/// Opens a file as the file browser's double-click does, for every provider (<see cref="IFileOpener"/>): a real archive, or a
/// container inside one that the file map browses in place, is browsed into; a document that merely is a container (.docx, .eml),
/// and anything else, opens with its default action, the map deciding.
/// </summary>
public sealed class MappedFileOpener(IVirtualFileSystem vfs, FileSystemFeatureRegistry registry) : IFileOpener
{
    public async ValueTask<FilePaneOpening> OpenAsync(string path, CancellationToken ct)
    {
        var expandable = await vfs.IsContainerAsync(path, ct) || (vfs.IsContainerName(Path.GetFileName(path)) && await vfs.ExistsAsync(path, ct));
        if (expandable && DefaultFileOpener.ExpandsInPlace(path)) return new FilePaneOpening.Browse(path);
        return new FilePaneOpening.Opened(ChangedPlace: await Opener.OpenAsync(path));
    }

    private DefaultFileOpener Opener => field ??= new DefaultFileOpener(registry);
}
