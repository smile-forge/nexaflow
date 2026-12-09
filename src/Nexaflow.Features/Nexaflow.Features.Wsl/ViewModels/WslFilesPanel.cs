using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl.ViewModels;

/// <summary>
/// The WSL page's Files panel: the folder the distro's shell is in, on the shared file pane, listed files first — they are what is
/// dragged onto the shell or the bar — then folders, named as Linux names them. It follows the shell as it moves; a folder opened changes
/// the shell into it, and a file opens in Nexaflow's viewer for it. A row's menu opens it, puts it on the clipboard for Explorer to paste,
/// or copies it out to a folder of this PC; a drag out carries each row as the path Windows reaches it by.
/// </summary>
internal sealed partial class WslFilesPanel : IFilePaneCommands
{
    private readonly IFileSystems _fileSystems;
    private readonly WslShellViewModel _page;
    private bool _started;

    /// <param name="fileSystems">The runtime's file systems, which the pane reads.</param>
    /// <param name="page">The page whose shell's folder is listed, which a folder opened changes and a copy out starts its job on.</param>
    public WslFilesPanel(IFileSystems fileSystems, WslShellViewModel page)
    {
        _fileSystems = fileSystems;
        _page        = page;

        Pane                  = fileSystems.CreatePane();
        Pane.Layout           = FilePaneLayout.List;
        Pane.Listing.Grouping = FilePaneGrouping.FilesFirst;
        Pane.Commands         = this;
    }

    public FilePaneModel Pane { get; }

    /// <summary>Shows <paramref name="folder"/>, where the shell now is; the first folder roots the pane.</summary>
    public Task FollowAsync(string folder)
    {
        if (string.IsNullOrEmpty(folder)) return Task.CompletedTask;
        if (_started) return Pane.Navigation.BrowseToAsync(folder);
        _started = true;
        return Pane.Navigation.StartAt(folder);
    }

    /// <summary>A folder opened is the shell changed into it; a file opens in Nexaflow's viewer for it.</summary>
    bool IFilePaneCommands.Open(FilePaneItem item)
    {
        OpenEntry(item);
        return true;
    }

    /// <summary>Each row dragged out as the path Windows reaches it by, so it drops on another program, the shell or the bar.</summary>
    async ValueTask<IReadOnlyList<string>> IFilePaneCommands.PathsToDragAsync(IReadOnlyList<FilePaneItem> items)
    {
        var paths = new List<string>(items.Count);
        foreach (var item in items)
            if (await _fileSystems.HandOverAsync(item.Path) is { } path) paths.Add(path);
        return paths;
    }

    /// <summary>One row's menu: open it, copy it for Explorer, copy it out to a folder of this PC.</summary>
    IReadOnlyList<FilePaneMenuEntry> IFilePaneCommands.MenuFor(IReadOnlyList<FilePaneItem> items)
        => items is [var item]
            ? [
                new FilePaneMenuEntry(default, null, Str.Get("Wsl.Files.Open"), OpenEntryCommand, item, AutomationId: "Wsl_FileOpen"),
                new FilePaneMenuEntry(default, null, Str.Get("Wsl.Files.Copy"), CopyEntryCommand, item, AutomationId: "Wsl_FileCopy"),
                new FilePaneMenuEntry(default, null, Str.Get("Wsl.Files.CopyToWindows"), CopyToWindowsCommand, item, AutomationId: "Wsl_FileCopyToWindows"),
              ]
            : [];

    IReadOnlyList<FilePaneMenuEntry> IFilePaneCommands.MenuForFolder(FilePaneTreeNode node) => [];

    bool IFilePaneCommands.CanRename(FilePaneItem item) => false;

    bool IFilePaneCommands.Rename(FilePaneItem item, string name) => false;

    /// <summary>A folder is changed into; a file opens in Nexaflow's viewer for it.</summary>
    [RelayCommand]
    private void OpenEntry(FilePaneItem item)
    {
        if (item.IsFolder || item.Place is not null) _page.ChangeInto(item.Path);
        else _page.OpenFile(item.Path);
    }

    /// <summary>The row on the clipboard as a file — by the path Windows reaches it by — for Explorer, or any program, to paste.</summary>
    [RelayCommand]
    private async Task CopyEntry(FilePaneItem item)
    {
        if (await _fileSystems.HandOverAsync(item.Path) is { } path) await _page.PutOnClipboardAsync(path);
    }

    /// <summary>The row copied to a folder of this PC the person picks.</summary>
    [RelayCommand]
    private Task CopyToWindows(FilePaneItem item) => _page.CopyToWindowsAsync(item.Path);
}
