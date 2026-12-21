using Nexaflow.AiHost.Catalog;
using Nexaflow.AiHost.Contracts;
using Nexaflow.AiHost.Provisioning;

namespace Nexaflow.AiHost.Client;

/// <summary>
/// The AI host's model store as an app sees it: the host alone keeps the store, reads its files and fetches them, whichever app
/// asks; the app knows what is here from what the host last said of the store (<see cref="RefreshAsync"/>, then each change it
/// tells of), and fetches and removes files by asking it — never by a path. What a fetch would take is weighed here the same way
/// the store weighs it (<see cref="StoreClaims"/>). It is first read the first time something asks what is here — reading it starts
/// the AI host, so it waits for something to need the models on this machine — and until then nothing is here: each file found is
/// told of as it is read (<see cref="Changed"/>).
/// </summary>
public sealed class AiHostModelStore : IModelAssetStore
{
    /// <summary>How long a fetch may go without a byte before it is given up on: a download's reports come many times a second.</summary>
    private static readonly TimeSpan FetchStall = TimeSpan.FromMinutes(5);

    private readonly IAiHost _host;
    /// <summary>Every file the catalog names, by its path in the store. Read when the host first tells of a file, never by the
    /// constructor: the store is made on the app's UI thread at start-up, and the catalog's first read parses its whole manifest.</summary>
    private readonly Lazy<IReadOnlyDictionary<string, ModelAsset>> _catalog = new(CatalogFiles);
    private volatile ModelStoreState _state = new([], new Dictionary<string, long>(), new Dictionary<string, long>(), null, "", false);
    private int _read;

    /// <summary>Whether the first read has been started, by a question or an asked-for read.</summary>
    private int _asked;

    private readonly TaskCompletionSource _firstRead = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once the store has first been read — by whatever first asked what is here, or a read asked for.</summary>
    public Task Read => _firstRead.Task;

    /// <summary>Starts the store's first read the first time something asks what is here, in the background.</summary>
    private void ReadWhenFirstAsked()
    {
        if (Interlocked.Exchange(ref _asked, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try { await RefreshAsync().ConfigureAwait(false); }
            catch (AiHostException) { }   // the host could not be reached: the next read asked for tries again
        });
    }
    private volatile IReadOnlyDictionary<string, ModelFileState> _files = new Dictionary<string, ModelFileState>();

    public AiHostModelStore(IAiHost host)
    {
        _host = host;
        host.ModelFilesChanged += (_, paths) => _ = OnChangedAsync(paths);
    }

    public event EventHandler<ModelAsset>? Changed;

    /// <summary>Whether the host's store holds an earlier CUDA pack: this machine had the pack, so an app may fetch the current one in
    /// its place without asking again.</summary>
    public bool HadEarlierRuntimePack => _state.EarlierRuntimePack;

    /// <summary>Reads the store from the host — starting one, where none runs. The first read tells of every file here, as each
    /// arrives later is told of: what asked what is here before then heard nothing was.</summary>
    /// <exception cref="AiHostException">The host could not be reached.</exception>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        await foreach (var reply in _host.SendAsync(id => new DescribeModelStore(id), FetchStall, ct).ConfigureAwait(false))
            if (reply is ModelStoreDescribed described) Take(described.State);
        Interlocked.Exchange(ref _asked, 1);
        if (Interlocked.Exchange(ref _read, 1) == 0)
            foreach (var file in _files.Values.Where(f => f.Here))
                if (_catalog.Value.TryGetValue(file.Path, out var asset)) Changed?.Invoke(this, asset);
        _firstRead.TrySetResult();
    }

    public bool Has(ModelAsset asset)
    {
        ReadWhenFirstAsked();
        return _files.TryGetValue(asset.RelativePath, out var file) && file.Here;
    }

    public long FetchBytes(IEnumerable<ModelAsset> assets) => Missing(assets).Where(a => !Adoptable(a)).Sum(a => a.Size);

    public ModelRoom RoomFor(IEnumerable<ModelAsset> assets)
    {
        var state = _state;
        var missing = Missing(assets).Where(a => !Adoptable(a)).ToList();
        var claims = StoreClaims.Of(missing, a => _files.TryGetValue(a.RelativePath, out var f) ? f.Partial : 0,
                                    archive => state.ArchivePartials.TryGetValue(archive.ArchiveSha256, out var kept) ? kept : 0);
        return new ModelRoom(StoreClaims.Weigh(claims, state.UnderWay), state.Free, state.Drive);
    }

    /// <exception cref="ModelRoomException">The store's drive has too little room left; nothing was fetched.</exception>
    /// <exception cref="AiHostException">The host refused or failed the fetch, or could not be reached.</exception>
    public async Task EnsureAllAsync(IReadOnlyList<ModelAsset> assets, IProgress<AssetProgress>? progress = null, CancellationToken ct = default)
    {
        var paths = assets.Select(a => a.RelativePath).Distinct(StringComparer.Ordinal).ToList();
        ModelRoom? short_ = null;
        try
        {
            await foreach (var reply in _host.SendAsync(id => new FetchModelFiles(id, paths), FetchStall, ct).ConfigureAwait(false))
            {
                if (reply is Progress { Stage: FetchModelFiles.Fetching } step) progress?.Report(new AssetProgress(step.Done, step.Total));
                else if (reply is NoRoomForModelFiles room) short_ = new ModelRoom(room.Bytes, room.Free, room.Drive);
            }
        }
        catch (AiHostException) when (short_ is { } room)
        {
            throw new ModelRoomException(room);
        }
        finally
        {
            await RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    public async Task RemoveAsync(ModelAsset asset, CancellationToken ct = default)
    {
        await foreach (var _ in _host.SendAsync(id => new RemoveModelFiles(id, [asset.RelativePath]), FetchStall, ct).ConfigureAwait(false)) { }
        await RefreshAsync(ct).ConfigureAwait(false);
    }

    private IEnumerable<ModelAsset> Missing(IEnumerable<ModelAsset> assets)
        => assets.Where(a => !Has(a)).DistinctBy(a => a.RelativePath, StringComparer.Ordinal);

    private bool Adoptable(ModelAsset asset) => _files.TryGetValue(asset.RelativePath, out var file) && file.Adoptable;

    private void Take(ModelStoreState state)
    {
        _files = state.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        _state = state;
    }

    /// <summary>The host says files changed: the store is read again, then each is told of — what runs a model it belongs to can run it
    /// now, or no longer.</summary>
    private async Task OnChangedAsync(IReadOnlyList<string> paths)
    {
        try { await RefreshAsync().ConfigureAwait(false); }
        catch (AiHostException) { return; }   // the host has gone: the next one is asked when something is
        foreach (var path in paths)
            if (_catalog.Value.TryGetValue(path, out var asset)) Changed?.Invoke(this, asset);
    }

    private static IReadOnlyDictionary<string, ModelAsset> CatalogFiles()
        => HostCatalog.Models.SelectMany(m => m.Files.Concat(m.Loras.SelectMany(l => l.Files)))
                             .Concat(HostCatalog.Tools.SelectMany(t => t.Files))
                             .Concat(CudaRuntimePack.Files)
                             .DistinctBy(f => f.RelativePath, StringComparer.Ordinal)
                             .ToDictionary(f => f.RelativePath, StringComparer.Ordinal);
}
