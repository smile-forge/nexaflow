using Nexaflow.Features.Common;
using Nexaflow.FilePane;

namespace Nexaflow.Features.Compressed.ViewModels;

/// <summary>
/// What the archive page does with its entries: a file opened goes to its own viewer, read out of the archive by the shell; a folder
/// opens where it stands, in the outline. Nothing is offered on a right-click, dragged out or renamed here — the archive is changed by
/// the page's own actions.
/// </summary>
internal sealed class ArchiveEntryCommands(IShellServices shell) : IFilePaneCommands
{
    public bool Open(FilePaneItem item)
    {
        if (item.IsFolder) return false;
        shell.HandleObject(item.Path);
        return true;
    }

    public IReadOnlyList<FilePaneMenuEntry> MenuFor(IReadOnlyList<FilePaneItem> items) => [];

    public IReadOnlyList<FilePaneMenuEntry> MenuForFolder(FilePaneTreeNode node) => [];

    public ValueTask<IReadOnlyList<string>> PathsToDragAsync(IReadOnlyList<FilePaneItem> items) => new([]);

    public bool CanRename(FilePaneItem item) => false;

    public bool Rename(FilePaneItem item, string name) => false;
}
