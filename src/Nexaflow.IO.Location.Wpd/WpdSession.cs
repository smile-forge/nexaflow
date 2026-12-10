using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.Versioning;

using Nexaflow.IO.Common.Locations;

namespace Nexaflow.IO.Location.Wpd;

/// <summary>
/// A phone or a camera as a location: its storages — internal storage, an SD card — are the folders at its root, and every path
/// below names objects by the names the device keeps, each resolved to its object id as it is first listed. A device opened for
/// reading only refuses every change, as it was told to.
/// <para>
/// A device has no rename that replaces, no ranged read and no copy on itself: a write is made whole when it commits, a read meant
/// to seek is spooled first, a move between folders is a copy and a delete, and a file replaced is deleted before its new bytes go.
/// </para>
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WpdSession : ILocationSession
{
    private readonly WpdDevice _device;
    private readonly ConcurrentDictionary<string, WpdObject> _known = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<(string Name, WpdStorage Storage)>? _storages;

    private WpdSession(WpdDevice device)
    {
        _device = device;
        // The device's own events — a storage shared on unlocking, a file added by the phone — make what was learnt stale.
        _device.Changed += Forget;
    }

    /// <summary>Opens the device at <paramref name="devicePath"/>, off the caller's thread: a locked phone can take its time.</summary>
    public static async ValueTask<WpdSession> OpenAsync(string devicePath, CancellationToken ct)
    {
        try { return new WpdSession(await Task.Run(() => WpdDevice.Open(devicePath), ct).ConfigureAwait(false)); }
        catch (System.Runtime.InteropServices.COMException e)
        {
            throw new LocationException(LocationError.Disconnected, null, e.Message, e);
        }
    }

    /// <summary>Raised when anything on the device may have changed.</summary>
    public event Action? Changed
    {
        add => _device.Changed += value;
        remove => _device.Changed -= value;
    }

    private void Forget()
    {
        _known.Clear();
        _storages = null;
    }

    // ── Paths ────────────────────────────────────────────────────────────────

    private static string Parent(string path)
    {
        var slash = path.TrimEnd('/').LastIndexOf('/');
        return slash <= 0 ? "/" : path[..slash];
    }

    private static string NameOf(string path) => path.TrimEnd('/')[(path.TrimEnd('/').LastIndexOf('/') + 1)..];

    private static string Child(string folder, string name) => folder == "/" ? "/" + name : folder + "/" + name;

    private static bool IsRoot(string path) => path is "/" or "";

    /// <summary>The storages, each under the name it is listed as: two sharing a description are told apart by a number.</summary>
    private IReadOnlyList<(string Name, WpdStorage Storage)> Storages()
    {
        if (_storages is { } known) return known;
        var named = new List<(string, WpdStorage)>();
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var storage in _device.Storages())
        {
            var name = storage.Name;
            for (var n = 2; !taken.Add(name); n++) name = $"{storage.Name} ({n})";
            named.Add((name, storage));
        }
        return _storages = named;
    }

    /// <summary>The object at <paramref name="path"/> — a storage stands as a folder — or null where there is none.</summary>
    private async Task<WpdObject?> FindAsync(string path, CancellationToken ct)
    {
        if (IsRoot(path)) return new WpdObject(string.Empty, string.Empty, IsFolder: true, 0, null);
        if (_known.TryGetValue(path, out var known)) return known;

        var parent = Parent(path);
        if (IsRoot(parent))
            return Storages().FirstOrDefault(s => string.Equals(s.Name, NameOf(path), StringComparison.OrdinalIgnoreCase)) is { Storage: { } storage }
                ? Remember(path, new WpdObject(storage.Id, NameOf(path), IsFolder: true, 0, null))
                : null;

        if (await FindAsync(parent, ct).ConfigureAwait(false) is not { IsFolder: true } folder) return null;
        await ListAsync(parent, folder, ct).ConfigureAwait(false);
        return _known.TryGetValue(path, out var found) ? found : null;
    }

    private async Task<WpdObject> FolderAsync(string path, CancellationToken ct)
        => await FindAsync(path, ct).ConfigureAwait(false) is { IsFolder: true } folder
            ? folder
            : throw new LocationException(LocationError.NotFound, path, $"There is no folder '{path}' on {_device.Name}.");

    private WpdObject Remember(string path, WpdObject found) => _known[path] = found;

    private async Task<IReadOnlyList<WpdObject>> ListAsync(string path, WpdObject folder, CancellationToken ct)
    {
        var listed = await Task.Run(() => _device.List(folder.Id, ct), ct).ConfigureAwait(false);
        foreach (var child in listed) Remember(Child(path, child.Name), child);
        return listed;
    }

    private static LocationEntry EntryOf(WpdObject found)
        => new(found.Name, found.IsFolder, found.IsFolder ? 0 : found.Size, found.Modified ?? DateTime.MinValue);

    // ── Reading ──────────────────────────────────────────────────────────────

    public async IAsyncEnumerable<LocationEntry> EnumerateAsync(string path, [EnumeratorCancellation] CancellationToken ct)
    {
        if (IsRoot(path))
        {
            foreach (var (name, _) in await Task.Run(Storages, ct).ConfigureAwait(false))
                yield return new LocationEntry(name, IsDirectory: true, 0, DateTime.MinValue);
            yield break;
        }

        var folder = await FolderAsync(path, ct).ConfigureAwait(false);
        foreach (var child in await ListAsync(path, folder, ct).ConfigureAwait(false)) yield return EntryOf(child);
    }

    public async ValueTask<LocationEntry?> GetEntryAsync(string path, CancellationToken ct)
        => await FindAsync(path, ct).ConfigureAwait(false) is { } found ? EntryOf(found) : null;

    /// <summary>The device reads front to back only, so a read meant to seek is spooled to a file first.</summary>
    public async ValueTask<Stream> OpenReadAsync(string path, ReadIntent intent, CancellationToken ct)
    {
        if (await FindAsync(path, ct).ConfigureAwait(false) is not { IsFolder: false } file)
            throw new LocationException(LocationError.NotFound, path, $"There is no file '{path}' on {_device.Name}.");

        var stream = await Task.Run(() => _device.OpenRead(file.Id), ct).ConfigureAwait(false);
        if (intent != ReadIntent.Random) return stream;

        await using (stream)
        {
            var spool = new FileStream(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920,
                                       FileOptions.DeleteOnClose | FileOptions.Asynchronous);
            await stream.CopyToAsync(spool, ct).ConfigureAwait(false);
            spool.Position = 0;
            return spool;
        }
    }

    // ── Changing ─────────────────────────────────────────────────────────────

    private void RefuseWhenReadOnly(string path)
    {
        if (_device.IsReadOnly)
            throw new LocationException(LocationError.AccessDenied, path, $"{_device.Name} lets this computer read its files, not change them.");
    }

    public ValueTask<ILocationWrite> BeginWriteAsync(string path, WriteMode mode, LocationEntry? expected, UnixFileMode? permissions,
                                                     CancellationToken ct)
    {
        RefuseWhenReadOnly(path);
        return ValueTask.FromResult<ILocationWrite>(new Write(this, path, mode, expected));
    }

    /// <summary>A write gathered in a file of its own and made whole on the device when it commits: a device is told a file's size
    /// before its bytes, and has no rename to swap a finished copy in.</summary>
    private sealed class Write(WpdSession session, string path, WriteMode mode, LocationEntry? expected) : ILocationWrite
    {
        private readonly FileStream _gathered = new(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920,
                                                    FileOptions.DeleteOnClose | FileOptions.Asynchronous);

        public Stream Content => _gathered;

        public async ValueTask CommitAsync(CancellationToken ct)
        {
            var folder = await session.FolderAsync(Parent(path), ct).ConfigureAwait(false);
            var there  = await session.FindAsync(path, ct).ConfigureAwait(false);

            if (there is not null && (mode == WriteMode.CreateNew || there.IsFolder))
                throw new LocationException(LocationError.Conflict, path, $"'{path}' is already on {session._device.Name}.");
            if (expected is not null && there is not null && !EntryOf(there).IsSameVersion(expected))
                throw new LocationException(LocationError.Conflict, path, $"'{path}' changed on {session._device.Name} since it was read.");

            // An append is the file's own bytes and then these.
            if (mode == WriteMode.Append && there is not null)
            {
                var added = new FileStream(Path.GetTempFileName(), FileMode.Create, FileAccess.ReadWrite, FileShare.None, 81920,
                                           FileOptions.DeleteOnClose | FileOptions.Asynchronous);
                await using (var before = await Task.Run(() => session._device.OpenRead(there.Id), ct).ConfigureAwait(false))
                    await before.CopyToAsync(added, ct).ConfigureAwait(false);
                _gathered.Position = 0;
                await _gathered.CopyToAsync(added, ct).ConfigureAwait(false);
                await Upload(added).ConfigureAwait(false);
                await added.DisposeAsync().ConfigureAwait(false);
            }
            else await Upload(_gathered).ConfigureAwait(false);

            async Task Upload(FileStream bytes)
            {
                if (there is not null) await Task.Run(() => session._device.Delete(there.Id, recursive: false), ct).ConfigureAwait(false);
                session._known.TryRemove(path, out _);
                bytes.Position = 0;
                var made = await session._device.WriteAsync(folder.Id, NameOf(path), bytes.Length, DateTime.Now, bytes, ct).ConfigureAwait(false);
                session.Remember(path, made);
            }
        }

        public ValueTask DisposeAsync() => _gathered.DisposeAsync();
    }

    public async ValueTask MoveAsync(string from, string to, bool replace, CancellationToken ct)
    {
        RefuseWhenReadOnly(from);
        if (await FindAsync(from, ct).ConfigureAwait(false) is not { } moving)
            throw new LocationException(LocationError.NotFound, from, $"There is no '{from}' on {_device.Name}.");
        if (await FindAsync(to, ct).ConfigureAwait(false) is { } there)
        {
            if (moving.IsFolder || there.IsFolder || !replace)
                throw new LocationException(LocationError.Conflict, to, $"'{to}' is already on {_device.Name}.");
            await DeleteAsync(to, recursive: false, ct).ConfigureAwait(false);
        }

        // In its own folder, a rename; anywhere else, a copy and a delete — a device moves nothing between folders itself.
        if (string.Equals(Parent(from), Parent(to), StringComparison.OrdinalIgnoreCase))
        {
            await Task.Run(() => _device.Rename(moving.Id, NameOf(to)), ct).ConfigureAwait(false);
            _known.TryRemove(from, out _);
            Remember(to, moving with { Name = NameOf(to) });
            return;
        }

        await CopyAcrossAsync(from, moving, to, ct).ConfigureAwait(false);
        await DeleteAsync(from, recursive: true, ct).ConfigureAwait(false);
    }

    private async Task CopyAcrossAsync(string from, WpdObject moving, string to, CancellationToken ct)
    {
        if (moving.IsFolder)
        {
            await CreateDirectoryAsync(to, ct).ConfigureAwait(false);
            foreach (var child in await ListAsync(from, moving, ct).ConfigureAwait(false))
                await CopyAcrossAsync(Child(from, child.Name), child, Child(to, child.Name), ct).ConfigureAwait(false);
            return;
        }

        var folder = await FolderAsync(Parent(to), ct).ConfigureAwait(false);
        await using var bytes = await Task.Run(() => _device.OpenRead(moving.Id), ct).ConfigureAwait(false);
        Remember(to, await _device.WriteAsync(folder.Id, NameOf(to), moving.Size, moving.Modified, bytes, ct).ConfigureAwait(false));
    }

    public async ValueTask DeleteAsync(string path, bool recursive, CancellationToken ct)
    {
        RefuseWhenReadOnly(path);
        if (IsRoot(path) || IsRoot(Parent(path)))
            throw new LocationException(LocationError.AccessDenied, path, $"A storage of {_device.Name} cannot be deleted.");
        if (await FindAsync(path, ct).ConfigureAwait(false) is not { } going)
            throw new LocationException(LocationError.NotFound, path, $"There is no '{path}' on {_device.Name}.");
        if (going.IsFolder && !recursive && (await ListAsync(path, going, ct).ConfigureAwait(false)).Count > 0)
            throw new LocationException(LocationError.Conflict, path, $"'{path}' still holds something.");

        await Task.Run(() => _device.Delete(going.Id, recursive), ct).ConfigureAwait(false);
        foreach (var gone in _known.Keys.Where(key => key.Equals(path, StringComparison.OrdinalIgnoreCase)
                                                  || key.StartsWith(path + "/", StringComparison.OrdinalIgnoreCase)).ToList())
            _known.TryRemove(gone, out _);
    }

    public async ValueTask CreateDirectoryAsync(string path, CancellationToken ct)
    {
        RefuseWhenReadOnly(path);
        if (await FindAsync(path, ct).ConfigureAwait(false) is { IsFolder: true }) return;
        if (IsRoot(Parent(path)))
            throw new LocationException(LocationError.AccessDenied, path, $"A storage of {_device.Name} cannot be made.");

        await CreateDirectoryAsync(Parent(path), ct).ConfigureAwait(false);
        var parent = await FolderAsync(Parent(path), ct).ConfigureAwait(false);
        Remember(path, await Task.Run(() => _device.CreateFolder(parent.Id, NameOf(path)), ct).ConfigureAwait(false));
    }

    /// <summary>The device says only that something on it changed, so a watch is told its own path.</summary>
    public ILocationWatch? Watch(string path, bool recursive) => new DeviceWatch(this, path);

    private sealed class DeviceWatch : ILocationWatch
    {
        private readonly WpdSession _session;
        private readonly string _path;

        public DeviceWatch(WpdSession session, string path)
        {
            _session = session;
            _path    = path;
            _session.Changed += OnChanged;
        }

        public event Action<string>? Changed;

        private void OnChanged() => Changed?.Invoke(_path);

        public void Dispose() => _session.Changed -= OnChanged;
    }

    public ILocationShell? Shell => null;

    public ValueTask DisposeAsync()
    {
        _device.Changed -= Forget;
        _device.Dispose();
        return ValueTask.CompletedTask;
    }
}
