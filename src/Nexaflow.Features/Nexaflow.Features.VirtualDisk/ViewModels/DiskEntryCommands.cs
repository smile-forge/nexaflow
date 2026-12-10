using Nexaflow.FilePane;

namespace Nexaflow.Features.VirtualDisk.ViewModels;

/// <summary>
/// What the "As Disk" page does with the image's entries: a folder opens where it stands, in the outline, and a file does nothing at
/// all — this tab is a read-only display of the image itself, never a launcher; its content is opened by browsing the image in the
/// file browser. Nothing is offered on a right-click, dragged out or renamed.
/// </summary>
internal sealed class DiskEntryCommands : IFilePaneCommands
{
    public bool Open(FilePaneItem item) => !item.IsFolder;

    public IReadOnlyList<FilePaneMenuEntry> MenuFor(IReadOnlyList<FilePaneItem> items) => [];

    public IReadOnlyList<FilePaneMenuEntry> MenuForFolder(FilePaneTreeNode node) => [];

    public ValueTask<IReadOnlyList<string>> PathsToDragAsync(IReadOnlyList<FilePaneItem> items) => new([]);

    public bool CanRename(FilePaneItem item) => false;

    public bool Rename(FilePaneItem item, string name) => false;
}
