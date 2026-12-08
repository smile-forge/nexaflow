using Nexaflow.FilePane;

namespace Nexaflow.Features.Common.FileSystems;

/// <summary>
/// One kind of place the app reaches — This PC, this computer's own disks, a WSL distro, a phone — published by the feature
/// that knows it. A provider answers, for the paths it owns, everything that means something different from one kind of place
/// to another: what a place holds and how it is kept up with, what its paths read as and what Windows is handed for them, what
/// opening a file does, what a copy or a move into or out of it takes, whether a delete can be taken back and which names it
/// refuses. Every file pane reads through the providers (<see cref="IFileSystems"/>), so a new kind of place is one provider in
/// its own feature, and shows up in every pane, picker and browser.
/// <para>
/// Discovered by reflection like every feature contribution and made once per workspace runtime, so a constructor is given
/// what any feature's is (<c>IShellServices</c>, the runtime's file system).
/// </para>
/// </summary>
public interface IFileSystemProvider
{
    /// <summary>Stable and unique: "this-pc", "windows", "wsl", "phone".</summary>
    string Id { get; }

    /// <summary>Of two providers owning a path, the higher answers; the computer's own disks own whatever nothing else does,
    /// and are lowest.</summary>
    int Order { get; }

    /// <summary>Whether this provider answers for <paramref name="path"/>.</summary>
    bool Owns(string path);

    /// <summary>Whether <paramref name="path"/> is on this computer, where Windows' own file calls and other programs reach it by the
    /// path <see cref="HandOverAsync"/> gives — what a picker opened for <see cref="FileReach.ThisComputer"/> offers.</summary>
    bool IsOnThisComputer(string path);

    /// <summary>Where a pane with nowhere else to be stands, when this provider is what offers it — This PC; null for any
    /// other.</summary>
    FilePaneHome? Home => null;

    // ── What a pane reads — the meanings IFilePaneSource gives them ──────────────────────────────────────────────────────

    /// <inheritdoc cref="IFilePaneSource.OpenFolderAsync"/>
    ValueTask<FilePaneFolder?> OpenFolderAsync(string path, CancellationToken ct);

    /// <inheritdoc cref="IFilePaneSource.ListAsync"/>
    IAsyncEnumerable<FilePaneItem> ListAsync(FilePaneFolder folder, FilePaneRead read, CancellationToken ct);

    /// <inheritdoc cref="IFilePaneSource.ChildFoldersAsync"/>
    Task<IReadOnlyList<FilePaneItem>> ChildFoldersAsync(string path, CancellationToken ct);

    /// <inheritdoc cref="IFilePaneSource.HasChildFoldersAsync"/>
    ValueTask<bool> HasChildFoldersAsync(string path, CancellationToken ct);

    /// <inheritdoc cref="IFilePaneSource.ParentOf"/>
    string? ParentOf(string path);

    /// <inheritdoc cref="IFilePaneSource.CrumbsOf"/>
    IReadOnlyList<FilePaneCrumb> CrumbsOf(string path);

    /// <inheritdoc cref="IFilePaneSource.IsWithin"/>
    bool IsWithin(string path, string folder);

    /// <inheritdoc cref="IFilePaneSource.Watch"/>
    IDisposable? Watch(FilePaneFolder folder, Action<FilePaneChange> changed);

    /// <inheritdoc cref="IFilePaneSource.OpenAsync"/>
    ValueTask<FilePaneOpening> OpenAsync(FilePaneItem item, CancellationToken ct);

    // ── What the rest of the app asks ─────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What <paramref name="path"/> reads as for <paramref name="use"/>: <c>C:\Users\me</c>, <c>wsl://Ubuntu/home/me</c>
    /// or <c>/home/me</c>, <c>Galaxy S21\Internal storage\DCIM</c>.</summary>
    string AddressOf(string path, FileAddress use);

    /// <summary>
    /// A path Windows can open for <paramref name="path"/> — what a drag out of the app, the clipboard, Open With and an outside
    /// program are handed: the file itself, the share Windows reaches it by, or a copy written out where nothing else will do.
    /// Null where nothing can be handed over.
    /// </summary>
    ValueTask<string?> HandOverAsync(string path, CancellationToken ct);

    /// <summary>What a copy or move takes at this provider's end of it — <paramref name="end"/> is which end — given the provider
    /// at the other (this one, for a copy within).</summary>
    FileTransferTerms TransferTerms(string path, FileTransferEnd end, IFileSystemProvider other);

    /// <summary>Whether deleting <paramref name="path"/> can be taken back (the Recycle Bin), or is for good and must be asked so.</summary>
    bool CanRecycle(string path);

    /// <summary>Why <paramref name="name"/> cannot be given to something in <paramref name="folder"/>, in the person's words, or
    /// null when it can.</summary>
    string? NameRefusal(string folder, string name);

    /// <summary>What this kind of place offers beyond what any file offers — a distro's "Open in its shell", a phone's
    /// "Copy to this PC" — for <paramref name="paths"/>, or the folder open when they are none.</summary>
    IReadOnlyList<IFileAction> VerbsFor(IReadOnlyList<string> paths, string? folder) => [];

    /// <summary>
    /// How a breadcrumb standing for <paramref name="place"/> reads — the place's own names and separator, and what Copy path
    /// gives — for a crumb this provider owns. Only a place's crumbs come here; every other crumb is the breadcrumb display
    /// filters' as ever.
    /// </summary>
    void DescribePlace(PlaceContent place, BreadcrumbDisplay display);
}

/// <summary>What a path is wanted as.</summary>
public enum FileAddress
{
    /// <summary>As people read it — the address bar, a tooltip, the assistant.</summary>
    Shown,

    /// <summary>What Copy path puts on the clipboard.</summary>
    Copied,

    /// <summary>What a shell on the place's own machine is given: <c>/home/me</c> in a distro.</summary>
    ForShell,
}

/// <summary>Which end of a copy or move a provider is asked about.</summary>
public enum FileTransferEnd
{
    /// <summary>What is copied or moved comes from here.</summary>
    From,

    /// <summary>It lands here.</summary>
    To,
}

/// <summary>What one end of a copy or move takes. Both ends are asked; the copy runs on what the two together say.</summary>
/// <param name="Verify">Every file is read back from where it landed and checked, a mismatch removed — a phone's flash, say.</param>
/// <param name="Refusal">Why it cannot be done at all — a read-only card — or null.</param>
public sealed record FileTransferTerms(bool Verify = false, string? Refusal = null)
{
    /// <summary>Nothing asked beyond an ordinary copy.</summary>
    public static FileTransferTerms Plain { get; } = new();

    /// <summary>What both ends together take: either's check, either's refusal.</summary>
    public FileTransferTerms With(FileTransferTerms other) => new(Verify || other.Verify, Refusal ?? other.Refusal);
}
