using System.Runtime.CompilerServices;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;

namespace Nexaflow.Session.FileSystems;

/// <summary>
/// The runtime's file systems as far as this computer goes: what a pane opened for <see cref="FileReach.ThisComputer"/> reads
/// through — a picker for a caller that hands the path to Windows' own calls. Home lists only the places on this computer; a place
/// elsewhere — a distro, a phone, the inside of an archive — is not opened; every row and folder outside this computer is left out.
/// Everything else is the runtime's.
/// </summary>
internal sealed class ThisComputerSource(RuntimeFileSystems all) : IFilePaneSource
{
    private bool OnThisComputer(string path) => all.ProviderFor(path).IsOnThisComputer(path);

    public FilePaneHome? Home => all.Home;

    public async ValueTask<FilePaneFolder?> OpenFolderAsync(string path, CancellationToken ct)
        => OnThisComputer(path) && await all.OpenFolderAsync(path, ct) is { InContainer: false } folder ? folder : null;

    public async IAsyncEnumerable<FilePaneItem> ListAsync(FilePaneFolder folder, FilePaneRead read, [EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var item in all.ListAsync(folder, read, ct))
            if (!item.InContainer && OnThisComputer(item.Path)) yield return item;
    }

    public async Task<IReadOnlyList<FilePaneItem>> ChildFoldersAsync(string path, CancellationToken ct)
        => [.. (await all.ChildFoldersAsync(path, ct)).Where(folder => OnThisComputer(folder.Path))];

    public ValueTask<bool> HasChildFoldersAsync(string path, CancellationToken ct) => all.HasChildFoldersAsync(path, ct);

    public string? ParentOf(string path) => all.ParentOf(path);

    public IReadOnlyList<FilePaneCrumb> CrumbsOf(string path) => all.CrumbsOf(path);

    public bool IsWithin(string path, string folder) => all.IsWithin(path, folder);

    public IDisposable? Watch(FilePaneFolder folder, Action<FilePaneChange> changed) => all.Watch(folder, changed);

    /// <summary>Nothing is browsed into past this computer: an archive opened here is a file, chosen as one.</summary>
    public async ValueTask<FilePaneOpening> OpenAsync(FilePaneItem item, CancellationToken ct)
    {
        var opening = await all.OpenAsync(item, ct);
        return opening is FilePaneOpening.Browse browse && !OnThisComputer(browse.Path) ? new FilePaneOpening.Opened(ChangedPlace: false) : opening;
    }
}
