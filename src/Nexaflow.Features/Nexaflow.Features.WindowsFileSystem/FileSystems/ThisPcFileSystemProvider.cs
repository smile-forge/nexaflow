using System.Runtime.CompilerServices;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.Common.ThisPc;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.FileSystems;

/// <summary>
/// This PC as a place a pane opens: home, listing every place there is to go — this computer's volumes, the cloud folders, a
/// distro, a phone — as the This PC contributors describe them. Each place is listed at once as reading and settled as its
/// contributor hears back from it, so an unplugged drive keeps nobody waiting; a place keeps its row from one listing to the
/// next, so what its probe finds lands on the row on screen.
/// </summary>
public sealed class ThisPcFileSystemProvider(IShellServices shell, IVirtualFileSystem vfs, FileSystemFeatureRegistry registry)
    : IFileSystemProvider
{
    /// <summary>The path This PC stands at: none, since it is no folder anywhere.</summary>
    public const string HomePath = "";

    /// <summary>Every place's row, by the path it is browsed at; touched only on the shell's thread.</summary>
    private readonly Dictionary<string, (FilePaneItem Row, bool Settled)> _places = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The places in This PC's order, as last listed.</summary>
    private IReadOnlyList<FilePaneItem> _listed = [];

    /// <summary>The rows whose contributor said their detail changed, to be probed again at the next listing — by the contributor's id,
    /// since the registry hands out a fresh contributor each time it is asked; touched only on the shell's thread.</summary>
    private readonly HashSet<(string ProviderId, string Id)> _restless = [];

    public string Id => "this-pc";

    /// <summary>Above every place it lists: home is the one path nothing else owns.</summary>
    public int Order => 1000;

    public bool Owns(string path) => path.Length == 0;

    /// <summary>This PC is where this computer's places are listed.</summary>
    public bool IsOnThisComputer(string path) => true;

    public FilePaneHome? Home => new(Str.Get("WindowsFileSystem.ThisPc.Title"), HomePath);

    public ValueTask<FilePaneFolder?> OpenFolderAsync(string path, CancellationToken ct)
        => new(new FilePaneFolder { Path = HomePath, IsHome = true });

    /// <summary>
    /// This PC's places, in the contributors' order. Read on the shell's thread, where the contributors answer from what they
    /// already know; a place not yet settled — or every place, when the person asked to read This PC again or has just come to
    /// it — is probed, and its row settled there as its contributor answers.
    /// </summary>
    public async IAsyncEnumerable<FilePaneItem> ListAsync(FilePaneFolder folder, FilePaneRead read, [EnumeratorCancellation] CancellationToken ct)
    {
        var places = await shell.RunOnUiAsync(() => Task.FromResult(Collect(read)));
        foreach (var place in places)
        {
            ct.ThrowIfCancellationRequested();
            yield return place;
        }
    }

    private IReadOnlyList<FilePaneItem> Collect(FilePaneRead read)
    {
        IReadOnlyList<ThisPcRow> rows;
        using (Timing.Measure("ThisPC.ThisPcItemSet.Collect"))
        {
            try { rows = ThisPcItemSet.Collect(registry.ThisPcItemProviders); }
            catch { return _listed = []; }   // never let a contributor break This PC itself
        }

        var listed = new List<FilePaneItem>(rows.Count);
        var seen   = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
        {
            var path = BrowsePathOf(row.Item);
            seen.Add(path);
            if (!_places.TryGetValue(path, out var known))
            {
                known = (new FilePaneItem
                {
                    Name     = row.Item.Label,
                    Path     = path,
                    IsFolder = true,
                    Place    = new PlaceFacts { Icon = IconOf(row.Item.Icon), KindLabel = row.Item.TypeLabel },
                }, Settled: false);
            }
            else
            {
                known.Row.Place!.KindLabel = row.Item.TypeLabel;
                known.Row.Place.Icon       = IconOf(row.Item.Icon);
            }

            // A place the reader came to, or asked to read again, is asked again, as is one its contributor said has changed; one that only
            // changed with the rest keeps what it said.
            var probe = !known.Settled || read != FilePaneRead.Changed || _restless.Contains((row.Provider.ProviderId, row.Item.Id));
            if (probe) known.Row.Place!.Status = PlaceStatus.Reading;
            _places[path] = (known.Row, Settled: known.Settled && !probe);
            listed.Add(known.Row);
            if (probe) _ = SettleAsync(row, known.Row);
        }

        _restless.Clear();
        foreach (var gone in _places.Keys.Where(path => !seen.Contains(path)).ToList()) _places.Remove(gone);
        Timing.Note("ThisPC.rows", listed.Count.ToString());
        return _listed = listed;
    }

    /// <summary>Settles a place from its contributor's probe — its name, room, format and picture once the device has answered,
    /// ready or not there, and whether it holds folders. Started on the shell's thread, and resumes there.</summary>
    private async Task SettleAsync(ThisPcRow row, FilePaneItem place)
    {
        using var _t = Timing.Measure($"ThisPC.Check {row.Item.Id} (probe + UI settle)");
        ThisPcItemDetail detail;
        try { detail = await row.DetailAsync(); }
        catch { detail = new ThisPcItemDetail { Available = false }; }

        var facts = place.Place!;
        if (detail.Label is { Length: > 0 } label) place.Name = label;
        facts.UsedBytes   = detail.UsedBytes;
        facts.TotalBytes  = detail.TotalBytes;
        if (detail.FileSystem is { } fileSystem) facts.FileSystem = fileSystem;
        if (detail.Icon is { } icon) facts.Icon = IconOf(icon);
        facts.HasChildren = detail.Available && detail.HasChildren;
        facts.Status      = !detail.Available ? PlaceStatus.Unavailable : detail.Stopped ? PlaceStatus.Stopped : PlaceStatus.Ready;
        facts.Note        = detail.Note;

        if (_places.TryGetValue(place.Path, out var known) && ReferenceEquals(known.Row, place))
            _places[place.Path] = (place, Settled: true);
    }

    /// <summary>Where a This PC row is browsed: a volume at its own root, a contributed location under its own virtual root
    /// (<c>::{id}</c>), never the folder behind it.</summary>
    private static string BrowsePathOf(ThisPcItem item)
        => item.Backing == ThisPcItemBacking.LocalPath ? VirtualMount.RootFor(item.Id) : item.TargetPath;

    /// <summary>The picture a contributor's kind of place is drawn with.</summary>
    private static PlaceIcon IconOf(ThisPcItemIcon icon) => icon switch
    {
        ThisPcItemIcon.Removable  => PlaceIcon.Removable,
        ThisPcItemIcon.Optical    => PlaceIcon.Optical,
        ThisPcItemIcon.Network    => PlaceIcon.Network,
        ThisPcItemIcon.Cloud      => PlaceIcon.Cloud,
        ThisPcItemIcon.Linux      => PlaceIcon.Linux,
        ThisPcItemIcon.SolidState => PlaceIcon.SolidState,
        ThisPcItemIcon.Phone      => PlaceIcon.Phone,
        _                         => PlaceIcon.Disk,
    };

    public Task<IReadOnlyList<FilePaneItem>> ChildFoldersAsync(string path, CancellationToken ct) => Task.FromResult(_listed);

    public ValueTask<bool> HasChildFoldersAsync(string path, CancellationToken ct) => new(true);

    public string? ParentOf(string path) => null;

    public IReadOnlyList<FilePaneCrumb> CrumbsOf(string path) => [new(Str.Get("WindowsFileSystem.ThisPc.Title"), HomePath)];

    public bool IsWithin(string path, string folder) => path.Length == 0 && folder.Length == 0;

    /// <summary>This PC changes when a contributor says so — a drive plugged in, a sync folder added in Options — or the runtime's
    /// mounts do; and a row is probed again when its contributor says its detail changed — a distro started. The contributors may say so
    /// from any thread.</summary>
    public IDisposable? Watch(FilePaneFolder folder, Action<FilePaneChange> changed)
    {
        void Changed() => _ = shell.RunOnUiAsync(() => changed(FilePaneChange.All));

        var contributors = new List<IThisPcItemProvider>();
        var details      = new List<(IThisPcItemProvider Contributor, Action<string> Told)>();
        var watching     = true;

        void Follow(IEnumerable<IThisPcItemProvider> those)
        {
            foreach (var contributor in those.Where(c => !contributors.Contains(c)))
            {
                Action<string> told = id => _ = shell.RunOnUiAsync(() =>
                {
                    _restless.Add((contributor.ProviderId, id));
                    changed(FilePaneChange.All);
                });
                contributors.Add(contributor);
                details.Add((contributor, told));
                contributor.Changed       += Changed;
                contributor.DetailChanged += told;
            }
        }

        Follow(registry.ThisPcItemProviders);
        vfs.MountsChanged += Changed;

        // The places a feature offers that come after the page: followed as they arrive, and the list read again with them.
        if (!registry.Arrived.IsCompleted)
            _ = registry.Arrived.ContinueWith(_ => shell.RunOnUiAsync(() =>
            {
                if (!watching) return;
                Follow(registry.ThisPcItemProviders);
                changed(FilePaneChange.All);
            }), TaskScheduler.Default);

        return new Unwatch(() =>
        {
            watching = false;
            foreach (var contributor in contributors) contributor.Changed -= Changed;
            foreach (var (contributor, told) in details) contributor.DetailChanged -= told;
            vfs.MountsChanged -= Changed;
        });
    }

    public ValueTask<FilePaneOpening> OpenAsync(FilePaneItem item, CancellationToken ct) => new(new FilePaneOpening.Browse(item.Path));

    public string AddressOf(string path, FileAddress use) => Str.Get("WindowsFileSystem.ThisPc.Title");

    public ValueTask<string?> HandOverAsync(string path, CancellationToken ct) => new((string?)null);

    /// <summary>This PC holds places, not files: nothing is copied into it.</summary>
    public FileTransferTerms TransferTerms(string path, FileTransferEnd end, IFileSystemProvider other)
        => new(Refusal: Str.Get("WindowsFileSystem.ThisPc.HoldsNoFiles"));

    public bool CanRecycle(string path) => false;

    public string? NameRefusal(string folder, string name) => Str.Get("WindowsFileSystem.ThisPc.HoldsNoFiles");

    /// <summary>This PC's crumb reads as its title, which the page gave it.</summary>
    public void DescribePlace(PlaceContent place, BreadcrumbDisplay display) { }

    private sealed class Unwatch(Action stop) : IDisposable
    {
        private Action? _stop = stop;
        public void Dispose() => Interlocked.Exchange(ref _stop, null)?.Invoke();
    }
}
