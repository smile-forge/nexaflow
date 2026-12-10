using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The file pane a picker browses: the runtime's file systems as far as the caller's <see cref="FileReach"/> goes, offering only the
/// files asked for — folders and places always, so the way to a file is there. A picker's rows are chosen, never acted on — no menu,
/// no drag, no rename — and opening a file chooses it; a folder or a place is browsed into.
/// </summary>
internal sealed class PickerPane : IFilePaneCommands
{
    private readonly FileReach _reach;
    private readonly Func<FilePaneItem, bool> _choose;

    /// <param name="fileSystems">The runtime's file systems.</param>
    /// <param name="reach">How far the picker goes, and so what its answer is named as.</param>
    /// <param name="offered">The files offered; null offers every file.</param>
    /// <param name="choose">What opening a file means to the picker — choosing it; true when it took the file.</param>
    public PickerPane(IFileSystems fileSystems, FileReach reach, Predicate<FilePaneItem>? offered, Func<FilePaneItem, bool> choose)
    {
        FileSystems   = fileSystems;
        _reach        = reach;
        _choose       = choose;
        Pane          = fileSystems.CreatePane(reach);
        Pane.Commands = this;
        Pane.ItemFilter = offered;
    }

    /// <summary>The files of <paramref name="extensions"/> (".exe"); null when they are null or empty, which offers every file.</summary>
    public static Predicate<FilePaneItem>? OfExtensions(IReadOnlyList<string>? extensions)
    {
        if (extensions is not { Count: > 0 }) return null;
        var offered = extensions.Select(ext => ext.StartsWith('.') ? ext : "." + ext).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return item => offered.Contains(Path.GetExtension(item.Name));
    }

    /// <summary>No file at all: a folder picker's pane lists folders and places only.</summary>
    public static Predicate<FilePaneItem> NoFiles { get; } = _ => false;

    public IFileSystems FileSystems { get; }

    public FilePaneModel Pane { get; }

    /// <summary>
    /// Opens the pane where the caller asked: the folder given, or the folder holding the file given — which is then the row
    /// returned, for the picker to select — or home when nothing is given or what is given cannot be opened.
    /// </summary>
    public async Task<FilePaneItem?> StartAsync(string? initialPath)
    {
        await Pane.Navigation.StartAtHome();
        if (string.IsNullOrWhiteSpace(initialPath)) return null;

        if (await OpensAsync(initialPath))
        {
            await Pane.Navigation.BrowseToAsync(initialPath);
            return null;
        }

        if (Pane.Source.ParentOf(initialPath) is not { } folder || !await OpensAsync(folder)) return null;
        await Pane.Navigation.BrowseToAsync(folder);
        await Pane.Listing.EntriesLoaded;
        return Pane.Listing.Entries.FirstOrDefault(row => string.Equals(row.Path, initialPath, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<bool> OpensAsync(string path)
    {
        try { return await Pane.Source.OpenFolderAsync(path, CancellationToken.None) is not null; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>What the caller is answered with for <paramref name="path"/>: the runtime's path, or — reaching this computer only —
    /// the path Windows names it by.</summary>
    public async Task<string> AnswerAsync(string path)
        => _reach == FileReach.ThisComputer ? await FileSystems.HandOverAsync(path) ?? path : path;

    /// <summary>Whether a file saved into <paramref name="folder"/> lands where this computer's own checks — room, a file already
    /// there, one in use — can be made.</summary>
    public bool IsOnThisComputer(string folder) => FileSystems.ProviderFor(folder).IsOnThisComputer(folder);

    /// <summary>How <paramref name="path"/> is shown to the reader.</summary>
    public string Shown(string path) => FileSystems.AddressOf(path, FileAddress.Shown);

    IReadOnlyList<FilePaneMenuEntry> IFilePaneCommands.MenuFor(IReadOnlyList<FilePaneItem> items) => [];

    IReadOnlyList<FilePaneMenuEntry> IFilePaneCommands.MenuForFolder(FilePaneTreeNode node) => [];

    ValueTask<IReadOnlyList<string>> IFilePaneCommands.PathsToDragAsync(IReadOnlyList<FilePaneItem> items) => new([]);

    bool IFilePaneCommands.CanRename(FilePaneItem item) => false;

    bool IFilePaneCommands.Rename(FilePaneItem item, string name) => false;

    bool IFilePaneCommands.Open(FilePaneItem item) => !item.IsFolder && item.Place is null && _choose(item);
}
