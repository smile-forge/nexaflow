using Nexaflow.FilePane;

namespace Nexaflow.Features.Common.FileSystems;

/// <summary>
/// The runtime's file system read as places — what a provider whose places the file system reaches lists with, so the provider adds
/// only what is its own: a folder opened with the facts that hold there, the rows it holds with what the listing said of each, the
/// folders in it as the tree shows them, the way down to it, what lies within it, and a watch kept on it.
/// </summary>
public interface IFilePlaces
{
    /// <summary>A folder, an archive browsable as one, or a place inside one — a round trip on a location — with how names are told
    /// apart there, whether its rows carry POSIX permissions and whether things can be made in it; null where it is no place to
    /// open. It carries no columns: those are its provider's.</summary>
    ValueTask<FilePaneFolder?> OpenFolderAsync(string path, CancellationToken ct);

    /// <summary>The folder's rows as the file system lists them, read once — names, sizes, times, flags — each with what its listing
    /// said beyond the row. A listing that stops part way throws there, after what was read; an entry that cannot be read is left
    /// out.</summary>
    IAsyncEnumerable<FilePlaceRow> ListAsync(FilePaneFolder folder, CancellationToken ct);

    /// <summary>The folders directly inside <paramref name="path"/>, sorted by name as the place compares names — never an archive's
    /// insides, which browse in the list; none where it cannot be read. Read off the caller's thread.</summary>
    Task<IReadOnlyList<FilePaneItem>> ChildFoldersAsync(string path, CancellationToken ct);

    /// <summary>Whether <paramref name="path"/> holds any folder.</summary>
    ValueTask<bool> HasChildFoldersAsync(string path, CancellationToken ct);

    /// <summary>The folder above <paramref name="path"/> as the file system has it — under a mount, up to the mount's root and no
    /// further; null at the top.</summary>
    string? ParentOf(string path);

    /// <summary>The way down to <paramref name="path"/>, each crumb labelled as the file system names it.</summary>
    IReadOnlyList<FilePaneCrumb> CrumbsOf(string path);

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or lies inside it, names compared as the folder's place
    /// compares them.</summary>
    bool IsWithin(string path, string folder);

    /// <summary>A watch on <paramref name="folder"/>: the shell's own on this disk, naming what changed; the location's where it
    /// can, saying only that something did; none inside an archive. <paramref name="changed"/> is heard on the shell's
    /// thread.</summary>
    IDisposable? Watch(FilePaneFolder folder, Action<FilePaneChange> changed);

    /// <summary><paramref name="path"/> as people read it: <c>D:\work</c>, <c>wsl://Ubuntu/home</c>.</summary>
    string DisplayPathOf(string path);

    /// <summary>The name of <paramref name="path"/>'s last segment as people read it.</summary>
    string DisplayNameOf(string path);
}

/// <summary>
/// A row a place lists, with what its listing said beyond what the row shows: what an archive's entry is packed down to, and where a
/// file in a cloud-synced folder stands — told in this computer's own words, which only a provider that knows them reads; null
/// elsewhere.
/// </summary>
public sealed record FilePlaceRow(FilePaneItem Item, long? PackedSize, object? CloudState);
