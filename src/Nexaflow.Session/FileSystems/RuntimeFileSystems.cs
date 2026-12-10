using Nexaflow.Features.Common.FileSystems;
using Nexaflow.FilePane;

namespace Nexaflow.Session.FileSystems;

/// <summary>
/// A workspace runtime's file-system providers as one (<see cref="IFileSystems"/>), and what every pane of the runtime reads
/// through (<see cref="IFilePaneSource"/>): each question handed to the provider owning the path it is about. The providers are
/// the features' — found once, the first time a path is asked about, and kept for the runtime's life.
/// </summary>
public sealed class RuntimeFileSystems : IFileSystems, IFilePaneSource
{
    private readonly Func<IReadOnlyList<IFileSystemProvider>> _discover;
    private readonly IFilePaneHost _host;
    private IReadOnlyList<IFileSystemProvider>? _providers;

    /// <param name="discover">The runtime's providers, as the features publish them; asked once, when first needed.</param>
    /// <param name="host">What every pane made here asks of the shell.</param>
    /// <param name="places">The runtime's file system read as places, for the providers whose places it reaches.</param>
    public RuntimeFileSystems(Func<IReadOnlyList<IFileSystemProvider>> discover, IFilePaneHost host, IFilePlaces places)
    {
        _discover = discover;
        _host     = host;
        Places    = places;
    }

    public IFilePlaces Places { get; }

    public IReadOnlyList<IFileSystemProvider> Providers => _providers ??= [.. _discover().OrderByDescending(p => p.Order)];

    public IFileSystemProvider ProviderFor(string path)
    {
        foreach (var provider in Providers)
            if (provider.Owns(path)) return provider;
        throw new InvalidOperationException($"No file-system provider owns '{path}'; the computer's own disks own whatever nothing else does, so one is missing.");
    }

    public IFilePaneSource Source => this;

    public FilePaneModel CreatePane(FileReach reach = FileReach.Anywhere)
        => new(reach == FileReach.ThisComputer ? new ThisComputerSource(this) : this, _host);

    public FilePaneRowSet CreateRowSet(string label, IReadOnlyList<FilePaneField> fields) => new(this, label, fields);

    public FilePaneModel CreatePane(FilePaneRowSet rows)
    {
        var pane = new FilePaneModel(rows, _host);
        pane.Listing.Grouping    = FilePaneGrouping.AsListed;
        pane.Listing.DefaultSort = FilePaneSortKeys.AsListed;
        pane.Listing.SortColumn  = FilePaneSortKeys.AsListed;
        return pane;
    }

    public string AddressOf(string path, FileAddress use) => ProviderFor(path).AddressOf(path, use);

    public ValueTask<string?> HandOverAsync(string path, CancellationToken ct = default) => ProviderFor(path).HandOverAsync(path, ct);

    public FileTransferTerms TransferTerms(IReadOnlyList<string> sources, string destinationFolder)
    {
        var to    = ProviderFor(destinationFolder);
        var terms = FileTransferTerms.Plain;
        foreach (var source in sources)
        {
            var from = ProviderFor(source);
            terms = terms.With(from.TransferTerms(source, FileTransferEnd.From, to))
                         .With(to.TransferTerms(destinationFolder, FileTransferEnd.To, from));
        }
        return terms;
    }

    public bool CanRecycle(string path) => ProviderFor(path).CanRecycle(path);

    public string? NameRefusal(string folder, string name) => ProviderFor(folder).NameRefusal(folder, name);

    // ── IFilePaneSource: each request to the provider owning its path ─────────────────────────────────────────────────────

    public FilePaneHome? Home
    {
        get
        {
            foreach (var provider in Providers)
                if (provider.Home is { } home) return home;
            return null;
        }
    }

    public ValueTask<FilePaneFolder?> OpenFolderAsync(string path, CancellationToken ct) => ProviderFor(path).OpenFolderAsync(path, ct);

    public IAsyncEnumerable<FilePaneItem> ListAsync(FilePaneFolder folder, FilePaneRead read, CancellationToken ct)
        => ProviderFor(folder.Path).ListAsync(folder, read, ct);

    public Task<IReadOnlyList<FilePaneItem>> ChildFoldersAsync(string path, CancellationToken ct) => ProviderFor(path).ChildFoldersAsync(path, ct);

    public ValueTask<bool> HasChildFoldersAsync(string path, CancellationToken ct) => ProviderFor(path).HasChildFoldersAsync(path, ct);

    public string? ParentOf(string path) => ProviderFor(path).ParentOf(path);

    public IReadOnlyList<FilePaneCrumb> CrumbsOf(string path) => ProviderFor(path).CrumbsOf(path);

    /// <summary>A path lies within a folder only on the same provider's places; the folder's provider compares the two.</summary>
    public bool IsWithin(string path, string folder)
    {
        var owner = ProviderFor(folder);
        return ReferenceEquals(owner, ProviderFor(path)) && owner.IsWithin(path, folder);
    }

    public IDisposable? Watch(FilePaneFolder folder, Action<FilePaneChange> changed) => ProviderFor(folder.Path).Watch(folder, changed);

    public ValueTask<FilePaneOpening> OpenAsync(FilePaneItem item, CancellationToken ct) => ProviderFor(item.Path).OpenAsync(item, ct);
}
