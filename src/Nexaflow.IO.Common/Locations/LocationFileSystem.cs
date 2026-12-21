using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Text;
using Nexaflow.IO.Common.Terminal;

namespace Nexaflow.IO.Common.Locations;

/// <summary>
/// One workspace runtime's file system: the shared <see cref="VirtualFileSystem"/> for real, archive and mounted
/// paths, plus the remote locations this runtime has connected and the locations its features publish. A
/// <c>::{id}\…</c> path routes to its location's session; every other path passes to the shared file system unchanged.
/// <para>
/// Sessions are per runtime, so this — not the process-wide instance — is what a feature is given. The sync IO
/// members serve local paths only and throw <see cref="LocationRequiresAsyncException"/> on a remote one; the async
/// members serve both. Archive work runs over local bytes: on a location this machine reaches as a Windows folder an
/// archive is read there and changed over a local copy (the archive members, in their own part of this class); on any
/// other location the archive members refuse a remote path with <see cref="NotSupportedException"/> and
/// <see cref="IsContainerAsync"/> answers false for one. Thread-safe.
/// </para>
/// </summary>
public sealed partial class LocationFileSystem : IVirtualFileSystem, ILocationPublisher, ILocationDirectory
{
    private readonly IVirtualFileSystem _shared;

    // Swapped wholesale, as the shared mount table is: every call reads it and connections change rarely.
    private LocationMount[] _locations = [];
    private IReadOnlyList<UnreachableLocation> _unreachable = [];

    /// <summary>The handler each mount's condition is followed by, so a mount let go stops being followed.</summary>
    private readonly ConcurrentDictionary<LocationMount, Action> _following = new();

    public LocationFileSystem(IVirtualFileSystem shared) => _shared = shared;

    // ── Locations ───────────────────────────────────────────────────────────

    /// <summary>Every connected location.</summary>
    public IReadOnlyList<LocationMount> Locations => Volatile.Read(ref _locations);

    /// <summary>Raised when a location is connected or let go. May fire on any thread.</summary>
    public event Action? LocationsChanged;

    public IReadOnlyList<MountedLocation> Mounted
        => [.. Volatile.Read(ref _locations).Select(l => new MountedLocation(
                l.Id, l.Label, l.Connection.Kind, l.Root, l.Capabilities, GetDisplayPath(l.Root)))];

    public IReadOnlyList<UnreachableLocation> Unreachable => Volatile.Read(ref _unreachable);

    event Action? ILocationDirectory.Changed
    {
        add    => LocationsChanged += value;
        remove => LocationsChanged -= value;
    }

    /// <summary>What a mounted location is doing now, as its pooled connection keeps track; ready when nothing does.</summary>
    public ValueTask<LocationCondition> ConditionAsync(string id, CancellationToken ct)
        => Volatile.Read(ref _locations).FirstOrDefault(l => IdEquals(l.Id, id))?.Condition is { } condition
            ? condition.GetConditionAsync(ct)
            : new(LocationCondition.Ready);

    public event Action<string>? ConditionChanged;

    public ValueTask<LocationSpace?> SpaceAsync(string id, CancellationToken ct)
        => Volatile.Read(ref _locations).FirstOrDefault(l => IdEquals(l.Id, id))?.Space is { } space
            ? space.GetSpaceAsync(ct)
            : new((LocationSpace?)null);

    /// <summary>Says a mount's condition changes as this file system's, with its id.</summary>
    private void Follow(LocationMount location)
    {
        if (location.Condition is not { } condition) return;
        Action told = () => ConditionChanged?.Invoke(location.Id);
        if (_following.TryAdd(location, told)) condition.ConditionChanged += told;
    }

    private void Unfollow(LocationMount location)
    {
        if (location.Condition is { } condition && _following.TryRemove(location, out var told)) condition.ConditionChanged -= told;
    }

    /// <summary>Sets the connections the runtime could not mount, with why, for <see cref="Unreachable"/>.</summary>
    public void ReportUnreachable(IReadOnlyList<UnreachableLocation> unreachable)
    {
        var previous = Interlocked.Exchange(ref _unreachable, unreachable);
        if (!previous.SequenceEqual(unreachable)) LocationsChanged?.Invoke();
    }

    /// <summary>Routes <c>::{id}</c> to the location, replacing one with the same id. Idempotent. Throws
    /// <see cref="ArgumentException"/> if the id is not path-segment-safe or already names a shared mount.</summary>
    public void RegisterLocation(LocationMount location)
    {
        if (!LocationPath.IsSegmentSafeId(location.Id))
            throw new ArgumentException(
                $"Location id '{location.Id}' must be non-empty and free of \\ / : — it forms a single path segment.",
                nameof(location));
        if (_shared.Mounts.Any(m => IdEquals(m.Id, location.Id)))
            throw new ArgumentException($"Location id '{location.Id}' already names a mount.", nameof(location));

        LocationMount[] current;
        while (true)
        {
            current = Volatile.Read(ref _locations);
            if (current.Contains(location)) return;
            var next = current.Where(l => !IdEquals(l.Id, location.Id)).Append(location).ToArray();
            if (ReferenceEquals(Interlocked.CompareExchange(ref _locations, next, current), current)) break;
        }
        foreach (var replaced in current.Where(l => IdEquals(l.Id, location.Id))) Unfollow(replaced);
        Follow(location);
        LocationsChanged?.Invoke();
    }

    /// <summary>Stops routing <c>::{id}</c>, if it was. The session itself belongs to its source.</summary>
    public void UnregisterLocation(string id)
    {
        LocationMount[] current;
        while (true)
        {
            current = Volatile.Read(ref _locations);
            if (!current.Any(l => IdEquals(l.Id, id))) return;
            var next = current.Where(l => !IdEquals(l.Id, id)).ToArray();
            if (ReferenceEquals(Interlocked.CompareExchange(ref _locations, next, current), current)) break;
        }
        foreach (var gone in current.Where(l => IdEquals(l.Id, id))) Unfollow(gone);
        LocationsChanged?.Invoke();
    }

    /// <summary>
    /// Routes <paramref name="location"/>'s paths until the handle returned is disposed — never in place of another: an id
    /// already routed, or naming a shared mount, is refused with <see cref="ArgumentException"/>.
    /// </summary>
    public IDisposable Publish(LocationMount location)
    {
        if (!LocationPath.IsSegmentSafeId(location.Id))
            throw new ArgumentException(
                $"Location id '{location.Id}' must be non-empty and free of \\ / : — it forms a single path segment.",
                nameof(location));
        if (_shared.Mounts.Any(m => IdEquals(m.Id, location.Id)))
            throw new ArgumentException($"Location id '{location.Id}' already names a mount.", nameof(location));

        while (true)
        {
            var current = Volatile.Read(ref _locations);
            if (current.Any(l => IdEquals(l.Id, location.Id)))
                throw new ArgumentException($"Location id '{location.Id}' already names a location.", nameof(location));
            var next = current.Append(location).ToArray();
            if (ReferenceEquals(Interlocked.CompareExchange(ref _locations, next, current), current)) break;
        }
        Follow(location);
        LocationsChanged?.Invoke();
        return new Publication(this, location);
    }

    /// <summary>Stops routing <paramref name="location"/>, if it is still what its id routes to.</summary>
    private void Withdraw(LocationMount location)
    {
        while (true)
        {
            var current = Volatile.Read(ref _locations);
            if (!current.Contains(location)) return;
            var next = current.Where(l => !l.Equals(location)).ToArray();
            if (ReferenceEquals(Interlocked.CompareExchange(ref _locations, next, current), current)) break;
        }
        Unfollow(location);
        LocationsChanged?.Invoke();
    }

    /// <summary>A published location's handle: disposing it withdraws the location, once.</summary>
    private sealed class Publication(LocationFileSystem files, LocationMount location) : IDisposable
    {
        private int _withdrawn;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _withdrawn, 1) == 0) files.Withdraw(location);
        }
    }

    private static bool IdEquals(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the path lies on a connected location: its mount, and what follows <c>::{id}\</c>.</summary>
    private bool TryRoute(string path, [NotNullWhen(true)] out LocationMount? location, out string remainder)
    {
        location  = null;
        remainder = string.Empty;
        if (string.IsNullOrEmpty(path) || !path.StartsWith(VirtualMount.Prefix, StringComparison.Ordinal)) return false;

        var body = path.AsSpan(VirtualMount.Prefix.Length);
        int sep  = body.IndexOfAny('\\', '/');
        var id   = sep < 0 ? body : body[..sep];
        foreach (var l in Volatile.Read(ref _locations))
        {
            if (!id.Equals(l.Id, StringComparison.OrdinalIgnoreCase)) continue;
            location  = l;
            remainder = sep < 0 ? string.Empty : body[(sep + 1)..].Trim(['\\', '/']).ToString();
            return true;
        }
        return false;
    }

    /// <summary>
    /// <see cref="TryRoute"/> for a change — a write, a move, a copy on the server, a delete, a new folder — which goes through
    /// the location however the path names it: by the location's own path, or by a Windows folder showing the location. That
    /// folder cannot keep what the location keeps: Windows replaces no file there, and a file moved over another takes none of
    /// its permissions.
    /// </summary>
    private bool TryRouteChange(string path, [NotNullWhen(true)] out LocationMount? location, out string remainder)
        => TryRoute(path, out location, out remainder) || (FromNative(path) is { } named && TryRoute(named, out location, out remainder));

    /// <summary>The path, for a sync member — which may not wait on the network, so a remote path is refused.</summary>
    private string Local(string path, [CallerMemberName] string member = "")
        => TryRoute(path, out _, out _) ? throw new LocationRequiresAsyncException(path, member) : path;



    private static string VirtualPathOf(LocationMount location, string providerPath)
    {
        var remainder = LocationPath.ToRemainder(providerPath);
        return remainder.Length == 0 ? location.Root : location.Root + "\\" + remainder;
    }

    /// <summary>A provider's entry as the VFS lists it: its name as a path segment.</summary>
    private static LocationEntry AsSegment(LocationEntry entry)
    {
        var segment = LocationPath.EncodeSegment(entry.Name);
        return ReferenceEquals(segment, entry.Name) ? entry : entry with { Name = segment };
    }

    /// <summary>Where the path is on this disk, when its location is reachable as a Windows folder; null otherwise — and
    /// null where a name on the way ends in a dot or a space, which Windows trims and so reads as its neighbour
    /// (<c>notes.</c> as <c>notes</c>), or that is no UTF-8, which Windows cannot name: such a file is reached only through
    /// the location.</summary>
    private static string? NativePathOf(LocationMount location, string remainder)
    {
        if (location is not { NativePaths: { } native, NativeRoots: [var root, ..] }) return null;
        root = root.TrimEnd('\\', '/');

        // A name that is no UTF-8 has no Windows name at all: WSL's file server shows its stray bytes as U+FFFD.
        var providerPath = LocationPath.ToProviderPath(remainder);
        if (PosixNames.HoldsStrayBytes(providerPath)) return null;
        var names = providerPath.Split('/', StringSplitOptions.RemoveEmptyEntries)
                                .Select(native.ToNativeName).ToList();
        if (names.Any(name => name.EndsWith('.') || name.EndsWith(' '))) return null;
        return names.Count == 0 ? root : root + "\\" + string.Join('\\', names);
    }

    /// <summary>The location path for a Windows path under one of a location's native roots, or null when it is under none.</summary>
    private string? FromNative(string realPath)
    {
        foreach (var location in Volatile.Read(ref _locations))
        {
            if (location.NativePaths is not { } native) continue;
            foreach (var root in location.NativeRoots)
            {
                var trimmed = root.TrimEnd('\\', '/');
                if (!realPath.StartsWith(trimmed, StringComparison.OrdinalIgnoreCase)) continue;
                if (realPath.Length > trimmed.Length && realPath[trimmed.Length] is not ('\\' or '/')) continue;

                var names = realPath[trimmed.Length..].Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
                var providerPath = names.Length == 0 ? "/" : "/" + string.Join('/', names.Select(native.FromNativeName));
                return VirtualPathOf(location, providerPath);
            }
        }
        return null;
    }

    // ── Sync: local paths only ──────────────────────────────────────────────

    public bool Exists(string path) => _shared.Exists(Local(path));

    public bool IsDirectory(string path) => _shared.IsDirectory(Local(path));

    public bool IsContainer(string path) => _shared.IsContainer(Local(path));

    public bool IsContainerName(string fileName) => _shared.IsContainerName(fileName);

    public long GetLength(string path) => _shared.GetLength(Local(path));

    public VirtualEntry? GetEntryInfo(string path) => _shared.GetEntryInfo(Local(path));

    public IReadOnlyList<VirtualEntry> EnumerateEntries(string path) => _shared.EnumerateEntries(Local(path));

    public Stream OpenRead(string path) => _shared.OpenRead(Local(path));

    public Stream OpenRead(string path, int bufferSize, bool useAsync) => _shared.OpenRead(Local(path), bufferSize, useAsync);

    public Stream OpenReadWrite(string path) => _shared.OpenReadWrite(Local(path));

    public byte[] ReadAllBytes(string path) => _shared.ReadAllBytes(Local(path));

    public string ReadAllText(string path, Encoding? encoding = null) => _shared.ReadAllText(Local(path), encoding);

    public void WriteAllBytes(string path, byte[] bytes) => _shared.WriteAllBytes(Local(path), bytes);

    public void WriteAllText(string path, string contents, Encoding? encoding = null)
        => _shared.WriteAllText(Local(path), contents, encoding);

    public void Replace(string path, byte[] newContent) => _shared.Replace(Local(path), newContent);

    public (string RealContainer, string? Inner) SplitOutermostContainer(string path)
        => TryRoute(path, out _, out _) ? (path, null) : _shared.SplitOutermostContainer(path);

    public ArchiveSummary? DescribeArchive(string containerPath) => _shared.DescribeArchive(Local(containerPath));

    public void ExtractAll(string containerPath, string destinationDir,
                           IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
        => _shared.ExtractAll(Local(containerPath), Local(destinationDir), progress, ct);

    public void CreateArchive(string archivePath, string sourceDir,
                              IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
        => _shared.CreateArchive(Local(archivePath), Local(sourceDir), progress, ct);

    public void CreateArchive(string archivePath, IReadOnlyList<string> sourcePaths,
                              IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
    {
        foreach (var source in sourcePaths) Local(source);
        _shared.CreateArchive(Local(archivePath), sourcePaths, progress, ct);
    }

    public void CreateArchive(string archivePath, IReadOnlyList<ArchiveWriteEntry> entries,
                              IProgress<TransferProgress>? progress = null, CancellationToken ct = default)
        => _shared.CreateArchive(Local(archivePath), entries, progress, ct);

    public bool CanCreate(string archiveFileName) => _shared.CanCreate(archiveFileName);

    public void Repackage(string sourcePath, string targetPath, ArchiveWriteOptions? options = null)
        => _shared.Repackage(Local(sourcePath), Local(targetPath), options);

    public void AddFiles(string containerPath, IReadOnlyList<(string SourcePath, string EntryName)> files)
    {
        foreach (var (source, _) in files) Local(source);
        _shared.AddFiles(Local(containerPath), files);
    }

    public void RegisterHandler(IArchiveHandler handler) => _shared.RegisterHandler(handler);

    // ── Mounts ──────────────────────────────────────────────────────────────

    public IReadOnlyList<VirtualMount> Mounts => _shared.Mounts;

    /// <summary>Adds the mount to the shared table. Throws <see cref="ArgumentException"/> if a location of this
    /// runtime already holds the id: inside a runtime, <c>::{id}</c> names exactly one place.</summary>
    public void RegisterMount(VirtualMount mount)
    {
        if (Volatile.Read(ref _locations).Any(l => IdEquals(l.Id, mount.Id)))
            throw new ArgumentException($"Mount id '{mount.Id}' already names a connected location.", nameof(mount));
        _shared.RegisterMount(mount);
    }

    public void UnregisterMount(string id) => _shared.UnregisterMount(id);

    public event Action? MountsChanged
    {
        add    => _shared.MountsChanged += value;
        remove => _shared.MountsChanged -= value;
    }

    // ── Paths ───────────────────────────────────────────────────────────────

    public VirtualBacking GetBacking(string path)
        => ArchiveOf(path) is { IsEntry: true } ? VirtualBacking.Materialized   // one entry of an archive, as anywhere
         : TryRoute(path, out var location, out var remainder)
            ? NativePathOf(location, remainder) is not null ? VirtualBacking.PassThrough : VirtualBacking.Remote
            : _shared.GetBacking(path);

    public string? TryResolveReal(string path)
        => ArchiveOf(path) is { IsEntry: true } ? null   // an entry has no file of its own
         : TryRoute(path, out var location, out var remainder) ? NativePathOf(location, remainder) : _shared.TryResolveReal(path);

    public string? TryToVirtual(string realPath) => FromNative(realPath) ?? _shared.TryToVirtual(realPath);

    // A ::{id}\… parent is found by its string alone, which the shared rule already does for any id.
    public string? GetParentPath(string path) => _shared.GetParentPath(path);

    public string GetDisplayName(string path)
    {
        if (!TryRoute(path, out var location, out var remainder)) return _shared.GetDisplayName(path);
        if (remainder.Length == 0) return location.Label;
        int sep = remainder.LastIndexOfAny(['\\', '/']);
        // A byte that is no part of a character reads as \xHH, as ls -b shows it.
        return PosixNames.Shown(LocationPath.DecodeSegment(sep < 0 ? remainder : remainder[(sep + 1)..]));
    }

    public IReadOnlyList<(string Label, string Path)> GetBreadcrumbs(string path)
    {
        if (!TryRoute(path, out var location, out var remainder)) return _shared.GetBreadcrumbs(path);
        var built  = location.Root;
        var crumbs = new List<(string, string)> { (location.Label, built) };
        foreach (var segment in remainder.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            built += "\\" + segment;
            crumbs.Add((PosixNames.Shown(LocationPath.DecodeSegment(segment)), built));
        }
        return crumbs;
    }

    public string GetDisplayPath(string path)
        => TryRoute(path, out var location, out var remainder)
            ? LocationPath.ToDisplayForm(location.Connection, LocationPath.ToProviderPath(remainder))
            : _shared.GetDisplayPath(path);

    public string? TryParseDisplayPath(string text)
    {
        if (LocationPath.TryParseDisplayForm(text, out var address))
            foreach (var location in Volatile.Read(ref _locations))
                if (LocationPath.Matches(address, location.Connection))
                    return VirtualPathOf(location, address.Path);
        return _shared.TryParseDisplayPath(text);
    }

    // ── Async ───────────────────────────────────────────────────────────────

    public async ValueTask<bool> ExistsAsync(string path, CancellationToken ct = default)
        => ArchiveOf(path) is { IsEntry: true } archive ? await _shared.ExistsAsync(archive.ReadPath, ct).ConfigureAwait(false)
         : TryRoute(path, out var location, out var remainder)
            ? await RemoteEntryAsync(location, remainder, ct).ConfigureAwait(false) is not null
            : await _shared.ExistsAsync(path, ct).ConfigureAwait(false);

    public async ValueTask<bool> IsDirectoryAsync(string path, CancellationToken ct = default)
        => ArchiveOf(path) is { IsEntry: true } archive ? await _shared.IsDirectoryAsync(archive.ReadPath, ct).ConfigureAwait(false)
         : TryRoute(path, out var location, out var remainder)
            ? (await RemoteEntryAsync(location, remainder, ct).ConfigureAwait(false))?.IsDirectory == true
            : await _shared.IsDirectoryAsync(path, ct).ConfigureAwait(false);

    public ValueTask<bool> IsContainerAsync(string path, CancellationToken ct = default)
        => ArchiveOf(path) is { } archive ? _shared.IsContainerAsync(archive.ReadPath, ct)
         : TryRoute(path, out _, out _)   ? ValueTask.FromResult(false)   // a remote file keeps no bytes here to open
         : _shared.IsContainerAsync(path, ct);

    public ValueTask<LocationEntry?> GetEntryAsync(string path, CancellationToken ct = default)
        => ArchiveOf(path) is { IsEntry: true } archive ? _shared.GetEntryAsync(archive.ReadPath, ct)
         : TryRoute(path, out var location, out var remainder)
            ? RemoteEntryAsync(location, remainder, ct)
            : _shared.GetEntryAsync(path, ct);

    private static async ValueTask<LocationEntry?> RemoteEntryAsync(LocationMount location, string remainder, CancellationToken ct)
    {
        var session = await location.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
        var entry   = await session.GetEntryAsync(LocationPath.ToProviderPath(remainder), ct).ConfigureAwait(false);
        return entry is null ? null : AsSegment(entry);
    }

    public IAsyncEnumerable<LocationEntry> EnumerateAsync(string path, CancellationToken ct = default)
        => ArchiveOf(path) is { } archive ? _shared.EnumerateAsync(archive.ReadPath, ct)   // the archive, or a folder in it
         : TryRoute(path, out var location, out var remainder)
            ? EnumerateRemoteAsync(location, remainder, ct)
            : _shared.EnumerateAsync(path, ct);

    private static async IAsyncEnumerable<LocationEntry> EnumerateRemoteAsync(
        LocationMount location, string remainder, [EnumeratorCancellation] CancellationToken ct)
    {
        var session = await location.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
        await foreach (var entry in session.EnumerateAsync(LocationPath.ToProviderPath(remainder), ct).ConfigureAwait(false))
            yield return AsSegment(entry);
    }

    public async ValueTask<Stream> OpenReadAsync(string path, ReadIntent intent, CancellationToken ct = default)
    {
        if (ArchiveOf(path) is { IsEntry: true } archive)
            return await _shared.OpenReadAsync(archive.ReadPath, intent, ct).ConfigureAwait(false);
        if (!TryRoute(path, out var location, out var remainder))
            return await _shared.OpenReadAsync(path, intent, ct).ConfigureAwait(false);
        var session = await location.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
        return await session.OpenReadAsync(LocationPath.ToProviderPath(remainder), intent, ct).ConfigureAwait(false);
    }

    public async ValueTask<ILocationWrite> BeginWriteAsync(string path, WriteMode mode, LocationEntry? expected = null,
                                                           UnixFileMode? permissions = null, CancellationToken ct = default)
    {
        if (ArchiveOf(path) is { IsEntry: true } archive)
            return await BeginArchiveEntryWriteAsync(archive, mode, expected, ct).ConfigureAwait(false);
        if (!TryRouteChange(path, out var location, out var remainder))
            return await _shared.BeginWriteAsync(path, mode, expected, permissions, ct).ConfigureAwait(false);
        var session = await location.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
        return await session.BeginWriteAsync(LocationPath.ToProviderPath(remainder), mode, expected, permissions, ct).ConfigureAwait(false);
    }

    public async ValueTask<byte[]> ReadAllBytesAsync(string path, CancellationToken ct = default)
    {
        if (!TryRoute(path, out _, out _)) return await _shared.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        await using var stream = await OpenReadAsync(path, ReadIntent.Whole, ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct).ConfigureAwait(false);
        return buffer.ToArray();
    }

    public async ValueTask<string> ReadAllTextAsync(string path, Encoding? encoding = null, CancellationToken ct = default)
    {
        if (!TryRoute(path, out _, out _)) return await _shared.ReadAllTextAsync(path, encoding, ct).ConfigureAwait(false);
        await using var stream = await OpenReadAsync(path, ReadIntent.Whole, ct).ConfigureAwait(false);
        // As File.ReadAllText reads: a byte-order mark wins, UTF-8 otherwise.
        using var reader = new StreamReader(stream, encoding ?? new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(ct).ConfigureAwait(false);
    }

    public ValueTask WriteAllBytesAsync(string path, byte[] bytes, CancellationToken ct = default)
        => TryRouteChange(path, out _, out _) ? WriteWholeAsync(path, bytes, ct) : _shared.WriteAllBytesAsync(path, bytes, ct);

    public ValueTask WriteAllTextAsync(string path, string contents, Encoding? encoding = null, CancellationToken ct = default)
        => TryRouteChange(path, out _, out _)
            ? WriteWholeAsync(path, VirtualFileSystem.EncodeText(contents, encoding), ct)
            : _shared.WriteAllTextAsync(path, contents, encoding, ct);

    public ValueTask ReplaceAsync(string path, byte[] newContent, CancellationToken ct = default)
        => TryRouteChange(path, out _, out _) ? WriteWholeAsync(path, newContent, ct) : _shared.ReplaceAsync(path, newContent, ct);

    /// <summary>A whole-content write to a remote file: atomic where the location renames, one upload where not.</summary>
    private async ValueTask WriteWholeAsync(string path, byte[] bytes, CancellationToken ct)
    {
        await using var write = await BeginWriteAsync(path, WriteMode.Replace, null, ct: ct).ConfigureAwait(false);
        await write.Content.WriteAsync(bytes, ct).ConfigureAwait(false);
        await write.CommitAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask MoveAsync(string from, string to, bool replace, CancellationToken ct = default)
    {
        if (ArchiveOf(from) is { IsEntry: true }) throw ChangedInsideArchive(from, nameof(MoveAsync));
        if (ArchiveOf(to) is { IsEntry: true })   throw ChangedInsideArchive(to, nameof(MoveAsync));

        bool fromRemote = TryRouteChange(from, out var source, out var sourceRest);
        bool toRemote   = TryRouteChange(to, out var target, out var targetRest);
        if (!fromRemote && !toRemote)
        {
            await _shared.MoveAsync(from, to, replace, ct).ConfigureAwait(false);
            return;
        }
        if (source is null || target is null || !IdEquals(source.Id, target.Id))
            throw new NotSupportedException(
                $"'{from}' and '{to}' are on different locations; moving between them copies the bytes, which is a transfer, not a rename.");

        var session = await source.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
        await session.MoveAsync(LocationPath.ToProviderPath(sourceRest), LocationPath.ToProviderPath(targetRest), replace, ct)
            .ConfigureAwait(false);
    }

    public async ValueTask CopyWithinAsync(string from, string to, bool replace, CancellationToken ct = default)
    {
        if (ArchiveOf(from) is { IsEntry: true } || ArchiveOf(to) is { IsEntry: true })
            throw new NotSupportedException($"'{from}' or '{to}' is inside an archive, which a server cannot copy within.");

        bool fromRemote = TryRouteChange(from, out var source, out var sourceRest);
        bool toRemote   = TryRouteChange(to, out var target, out var targetRest);
        if (!fromRemote || !toRemote || !IdEquals(source!.Id, target!.Id)
            || !source.Capabilities.HasFlag(LocationCapabilities.ServerSideCopy))
            throw new NotSupportedException($"'{from}' and '{to}' are not on one location that copies on its server.");

        var session = await source.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
        await session.CopyWithinAsync(LocationPath.ToProviderPath(sourceRest), LocationPath.ToProviderPath(targetRest), replace, ct)
            .ConfigureAwait(false);
    }

    public async ValueTask DeleteAsync(string path, bool recursive, CancellationToken ct = default)
    {
        if (ArchiveOf(path) is { IsEntry: true }) throw ChangedInsideArchive(path, nameof(DeleteAsync));
        if (!TryRouteChange(path, out var location, out var remainder))
        {
            await _shared.DeleteAsync(path, recursive, ct).ConfigureAwait(false);
            return;
        }
        var session = await location.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
        await session.DeleteAsync(LocationPath.ToProviderPath(remainder), recursive, ct).ConfigureAwait(false);
    }

    public async ValueTask CreateDirectoryAsync(string path, CancellationToken ct = default)
    {
        if (ArchiveOf(path) is { IsEntry: true }) throw ChangedInsideArchive(path, nameof(CreateDirectoryAsync));
        if (!TryRouteChange(path, out var location, out var remainder))
        {
            await _shared.CreateDirectoryAsync(path, ct).ConfigureAwait(false);
            return;
        }
        var session = await location.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
        await session.CreateDirectoryAsync(LocationPath.ToProviderPath(remainder), ct).ConfigureAwait(false);
    }

    public async ValueTask<ILocationWatch?> WatchChangesAsync(string path, bool recursive, CancellationToken ct = default)
    {
        if (!TryRoute(path, out var location, out var remainder))
            return await _shared.WatchChangesAsync(path, recursive, ct).ConfigureAwait(false);
        if ((location.Capabilities & LocationCapabilities.Watch) == 0) return null;

        var session = await location.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
        return session.Watch(LocationPath.ToProviderPath(remainder), recursive) is { } watch
            ? new RoutedLocationWatch(watch, providerPath => VirtualPathOf(location, providerPath))
            : null;
    }

    public LocationCapabilities GetCapabilities(string path)
        => TryRoute(path, out var location, out _) ? location.Capabilities : _shared.GetCapabilities(path);

    public StringComparison GetNameComparison(string path)
        => TryRoute(path, out var location, out _) || (FromNative(path) is { } named && TryRoute(named, out location, out _))
            ? LocationPath.Comparison(location.Capabilities)
            : _shared.GetNameComparison(path);

    public bool IsOnLocation(string path) => TryRoute(path, out _, out _) || FromNative(path) is not null;

    public string ChildPath(string folder, string name)
        => OnLocation(folder) is { } located
            ? located.TrimEnd('\\', '/') + "\\" + LocationPath.EncodeSegment(name)
            : _shared.ChildPath(folder, name);

    public bool CanName(string folder, string name)
        => OnLocation(folder) is null
            ? _shared.CanName(folder, name)
            : name.Length > 0 && name is not ("." or "..") && name.IndexOfAny(['/', '\0']) < 0;

    /// <summary>The location's path of <paramref name="path"/>, named by it or by a Windows folder showing the location; null
    /// off every location.</summary>
    private string? OnLocation(string path) => TryRoute(path, out _, out _) ? path : FromNative(path);

    public async ValueTask<ITerminalLauncher?> GetTerminalLauncherAsync(string path, CancellationToken ct = default)
    {
        if (!TryRoute(path, out var location, out _))
            return await _shared.GetTerminalLauncherAsync(path, ct).ConfigureAwait(false);
        if ((location.Capabilities & LocationCapabilities.Shell) == 0)
            throw new NotSupportedException($"'{location.Label}' has no shell.");

        var session = await location.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
        var shell   = session.Shell ?? throw new NotSupportedException($"'{location.Label}' offers no shell now.");
        return new RoutedShell(this, location, shell);
    }

    /// <summary>A location's shell taking this file system's paths: a working folder on the same location is handed to the
    /// shell as its provider path, and anything else starts the shell in its own home.</summary>
    private sealed class RoutedShell(LocationFileSystem files, LocationMount location, ILocationShell shell) : ITerminalLauncher
    {
        public ValueTask<ITerminalTransport> LaunchAsync(TerminalLaunch launch, CancellationToken ct)
        {
            string? folder = launch.WorkingDirectory is { } path
                             && files.TryRoute(path, out var on, out var remainder) && IdEquals(on.Id, location.Id)
                ? LocationPath.ToProviderPath(remainder)
                : null;
            return shell.LaunchAsync(launch with { WorkingDirectory = folder }, ct);
        }

        public ValueTask<IReadOnlySet<string>> ListCommandsAsync(CancellationToken ct) => shell.ListCommandsAsync(ct);
    }

    public IProgramHost? GetProgramHost(string folderPath)
        => TryRouteChange(folderPath, out var location, out _)
            ? (location.Capabilities & LocationCapabilities.Shell) != 0 ? new LocationProgramHost(this, location) : null
            : _shared.GetProgramHost(folderPath);

    /// <summary>A location's host running programs on this file system's paths: each run asks the pool for the session, so a
    /// host kept while the link drops and comes back runs on the session that replaced it.</summary>
    private sealed class LocationProgramHost(LocationFileSystem files, LocationMount location) : IProgramHost
    {
        public string Label => location.Label;

        public string? HostPathOf(string path)
            => files.TryRouteChange(path, out var on, out var remainder) && IdEquals(on.Id, location.Id)
                ? LocationPath.ToProviderPath(remainder)
            : null;

                public string PathOnLocation(string hostPath) => VirtualPathOf(location, hostPath);

        public async ValueTask<ProgramExit> RunProgramAsync(ProgramRun run, IProgress<string>? lines, CancellationToken ct)
        {
            var folder  = HostPathOf(run.WorkingDirectory)
                          ?? throw new ArgumentException($"'{run.WorkingDirectory}' is not on '{location.Label}'.", nameof(run));
            var session = await location.Sessions.GetSessionAsync(ct).ConfigureAwait(false);
            var shell   = session.Shell ?? throw new NotSupportedException($"'{location.Label}' offers no shell now.");
            return await shell.RunProgramAsync(run with { WorkingDirectory = folder }, lines, ct).ConfigureAwait(false);
        }
    }

    public ValueTask<string> MaterializeFileAsync(string path, CancellationToken ct = default)
        => ArchiveOf(path) is { IsEntry: true } archive ? _shared.MaterializeFileAsync(archive.ReadPath, ct)
         : !TryRoute(path, out var location, out var remainder)
            ? _shared.MaterializeFileAsync(path, ct)
            : NativePathOf(location, remainder) is { } native
                ? ValueTask.FromResult(native)
                : ValueTask.FromException<string>(new NotSupportedException($"'{path}' is on a remote location, which keeps no copy of it on this disk."));
}
