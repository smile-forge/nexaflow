using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;
using Nexaflow.IO.Terminal;

namespace Nexaflow.Features.Console.ViewModels;

/// <summary>
/// The Console's Files panel: the folder its shell is in, on the shared file pane, listed files first — they are what is dragged onto
/// the console or the AI bar — then folders. It follows the shell as it moves; a folder opened changes the shell into it; a file is
/// there to be dragged, not run, and goes out as the path Windows names it by. Nothing is offered on a right-click and nothing is
/// renamed here: the shell beside it is where a folder is worked on.
/// </summary>
internal sealed class ConsoleFilesPanel : IFilePaneCommands
{
    private readonly IFileSystems _fileSystems;
    private readonly TerminalSession _session;
    private readonly Action<string> _send;
    private bool _started;

    /// <param name="fileSystems">The runtime's file systems, which the pane reads.</param>
    /// <param name="session">The shell whose folder is listed.</param>
    /// <param name="send">Runs a command in the shell: a folder opened is a cd.</param>
    public ConsoleFilesPanel(IFileSystems fileSystems, TerminalSession session, Action<string> send)
    {
        _fileSystems = fileSystems;
        _session     = session;
        _send        = send;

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

    /// <summary>A folder opened is the shell changed into it; a file is there to be dragged, so opening it does nothing.</summary>
    bool IFilePaneCommands.Open(FilePaneItem item)
    {
        if ((item.IsFolder || item.Place is not null) && _session.Dialect.FormatCdCommand(item.Path) is { } cd) _send(cd);
        return true;
    }

    /// <summary>Each row dragged out as the path Windows names it by, so it drops on another program, the console or the bar.</summary>
    async ValueTask<IReadOnlyList<string>> IFilePaneCommands.PathsToDragAsync(IReadOnlyList<FilePaneItem> items)
    {
        var paths = new List<string>(items.Count);
        foreach (var item in items)
            if (await _fileSystems.HandOverAsync(item.Path) is { } path) paths.Add(path);
        return paths;
    }

    IReadOnlyList<FilePaneMenuEntry> IFilePaneCommands.MenuFor(IReadOnlyList<FilePaneItem> items) => [];

    IReadOnlyList<FilePaneMenuEntry> IFilePaneCommands.MenuForFolder(FilePaneTreeNode node) => [];

    bool IFilePaneCommands.CanRename(FilePaneItem item) => false;

    bool IFilePaneCommands.Rename(FilePaneItem item, string name) => false;
}
