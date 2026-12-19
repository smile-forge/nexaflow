using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.IO.Location.Memory;

/// <summary>
/// A host the memory provider connects to: one tree of files and folders that outlives its sessions, so a dropped
/// session reconnects to the same content — what a server is to a real provider. Every operation waits
/// <see cref="Latency"/> first, so a regression in how many round trips something takes shows as time.
/// </summary>
public sealed class MemoryLocationHost
{
    private static readonly ConcurrentDictionary<string, MemoryLocationHost> PublishedHosts = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly Dictionary<string, Node> _nodes;
    private long _clock = DateTime.Now.Ticks;

    public MemoryLocationHost(string name, TimeSpan latency, bool caseSensitive = true, string? password = null)
    {
        Name          = name;
        Latency       = latency;
        CaseSensitive = caseSensitive;
        Password      = password;
        _nodes = new Dictionary<string, Node>(caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase)
        {
            ["/"] = new Node(IsDirectory: true, [], DateTime.Now),
        };
    }

    /// <summary>Makes <paramref name="host"/> reachable by its name from the discovered provider
    /// (<see cref="MemoryLocationProvider()"/>), as a server is reachable by its address.</summary>
    public static void Publish(MemoryLocationHost host) => PublishedHosts[host.Name] = host;

    /// <summary>Takes the host named <paramref name="name"/> off the network.</summary>
    public static void Withdraw(string name) => PublishedHosts.TryRemove(name, out _);

    /// <summary>The published host named <paramref name="name"/>, or null when none answers to it.</summary>
    public static MemoryLocationHost? Published(string name) => PublishedHosts.GetValueOrDefault(name);

    public string Name { get; }

    public TimeSpan Latency { get; }

    public bool CaseSensitive { get; }

    /// <summary>The password a connect must present, or null to accept any.</summary>
    public string? Password { get; }

    /// <summary>Whether the host copies on its server (<see cref="LocationCapabilities.ServerSideCopy"/>), and how many
    /// times it has been asked to.</summary>
    public bool CopiesOnServer { get; init; }

    public int ServerCopies;

    /// <summary>Whether the host keeps POSIX permission bits (<see cref="LocationCapabilities.Permissions"/>): a file a write
    /// makes is given the bits asked of it, one it replaces keeps its own.</summary>
    public bool KeepsPermissions { get; init; }

    /// <summary>The room its sessions say its volume has, or null for a host that does not say.</summary>
    public LocationSpace? Space { get; set; }

    /// <summary>What answers a program run on this host, or null for a host with no shell. Set before the location is mounted,
    /// it gives the provider <see cref="LocationCapabilities.Shell"/>; it may throw as a host does — a
    /// <see cref="LocationException"/> for a program that is not there.</summary>
    public Func<ProgramRun, ProgramExit>? Programs { get; set; }

    /// <summary>Every program run on this host, in the order asked, with the provider's own paths.</summary>
    public ConcurrentQueue<ProgramRun> Runs { get; } = new();

    /// <summary>How many sessions have connected to the host, and how many of them have been closed.</summary>
    public int Connects, Disconnects;

    /// <summary>Bumped by <see cref="Drop"/>: a session from an older generation finds its link gone.</summary>
    public int Generation { get; private set; }

    /// <summary>Drops every live session, as a server restart or a network blip does.</summary>
    public void Drop()
    {
        lock (_gate) Generation++;
    }

    /// <summary>One file or folder of the tree, by its path.</summary>
    public sealed record Node(bool IsDirectory, byte[] Content, DateTime Modified, UnixFileMode? Mode = null);

    /// <summary>Runs <paramref name="work"/> on the tree under the host's lock — what a test seeds or reads it with.</summary>
    public T With<T>(Func<Dictionary<string, Node>, T> work)
    {
        lock (_gate) return work(_nodes);
    }

    /// <summary>A modified time later than every one handed out before, so two writes are always two versions.</summary>
    internal DateTime NextStamp()
    {
        lock (_gate) return new DateTime(_clock += TimeSpan.TicksPerSecond, DateTimeKind.Local);
    }

    internal static string ParentOf(string path)
    {
        int slash = path.LastIndexOf('/');
        return slash <= 0 ? "/" : path[..slash];
    }

    internal static string NameOf(string path) => path == "/" ? string.Empty : path[(path.LastIndexOf('/') + 1)..];

    internal static string Join(string folder, string name) => folder == "/" ? "/" + name : folder + "/" + name;
}

/// <summary>An <see cref="ILocationProvider"/> over <see cref="MemoryLocationHost"/>s, for the contract suite, the
/// session pool and the routing tests that need a remote location without a network.</summary>
public sealed class MemoryLocationProvider : ILocationProvider
{
    private readonly MemoryLocationHost? _host;

    /// <summary>The backend as the app discovers it: it reaches whichever published host a connection names
    /// (<see cref="MemoryLocationHost.Publish"/>).</summary>
    public MemoryLocationProvider() { }

    /// <summary>A backend reaching <paramref name="host"/> alone.</summary>
    public MemoryLocationProvider(MemoryLocationHost host) => _host = host;

    public string Kind => "memory";

    public LocationCapabilities Capabilities
        => LocationCapabilities.RandomRead | LocationCapabilities.AtomicRename
           | (_host is not { CaseSensitive: false } ? LocationCapabilities.CaseSensitive : LocationCapabilities.None)
           | (_host is { CopiesOnServer: true } ? LocationCapabilities.ServerSideCopy : LocationCapabilities.None)
           | (_host is { KeepsPermissions: true } ? LocationCapabilities.Permissions : LocationCapabilities.None)
           | (_host is { Programs: not null } ? LocationCapabilities.Shell : LocationCapabilities.None);

    public async ValueTask<ILocationSession> ConnectAsync(ConnectionProfile profile, ICredentialSource credentials, CancellationToken ct)
    {
        var host = _host ?? MemoryLocationHost.Published(profile.Host);
        if (host is null || !string.Equals(profile.Host, host.Name, StringComparison.OrdinalIgnoreCase))
            throw new LocationException(LocationError.Disconnected, null, $"No host named '{profile.Host}' answered.");

        await Task.Delay(host.Latency, ct);
        if (host.Password is not null
            && await credentials.GetSecretAsync(profile, SecretKind.Password, ct) != host.Password)
            throw new LocationException(LocationError.AuthFailed, null, $"'{profile.User}' could not sign in to '{profile.Host}'.");
        Interlocked.Increment(ref host.Connects);
        return new MemoryLocationSession(host, host.Generation);
    }
}

public sealed class MemoryLocationSession : ILocationSession
{
    private readonly MemoryLocationHost host;
    private readonly int generation;

    internal MemoryLocationSession(MemoryLocationHost host, int generation)
    {
        this.host       = host;
        this.generation = generation;
    }

    private async ValueTask HopAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (host.Latency > TimeSpan.Zero) await Task.Delay(host.Latency, ct);
        if (host.Generation != generation)
            throw new LocationException(LocationError.Disconnected, null, $"The link to '{host.Name}' dropped.");
    }

    private static LocationEntry EntryOf(string path, MemoryLocationHost.Node node)
        => new(MemoryLocationHost.NameOf(path), node.IsDirectory, node.Content.Length, node.Modified) { Mode = node.Mode };

    public async IAsyncEnumerable<LocationEntry> EnumerateAsync(string path, [EnumeratorCancellation] CancellationToken ct)
    {
        await HopAsync(ct);
        var children = host.With(nodes =>
        {
            if (!nodes.TryGetValue(path, out var folder) || !folder.IsDirectory)
                throw new LocationException(LocationError.NotFound, path, $"No folder at '{path}'.");
            return nodes.Where(n => n.Key != "/" && MemoryLocationHost.ParentOf(n.Key) == path)
                        .Select(n => EntryOf(n.Key, n.Value))
                        .ToList();
        });
        foreach (var child in children)
        {
            ct.ThrowIfCancellationRequested();
            yield return child;
        }
    }

    public async ValueTask<LocationEntry?> GetEntryAsync(string path, CancellationToken ct)
    {
        await HopAsync(ct);
        return host.With(nodes => nodes.TryGetValue(path, out var node) ? EntryOf(path, node) : null);
    }

    public async ValueTask<Stream> OpenReadAsync(string path, ReadIntent intent, CancellationToken ct)
    {
        await HopAsync(ct);
        var content = host.With(nodes => nodes.TryGetValue(path, out var node) && !node.IsDirectory
            ? node.Content
            : throw new LocationException(LocationError.NotFound, path, $"No file at '{path}'."));
        return new MemoryStream(content, writable: false);
    }

    public async ValueTask<ILocationWrite> BeginWriteAsync(string path, WriteMode mode, LocationEntry? expected, UnixFileMode? permissions, CancellationToken ct)
    {
        await HopAsync(ct);
        host.With(nodes =>
        {
            if (!nodes.TryGetValue(MemoryLocationHost.ParentOf(path), out var parent) || !parent.IsDirectory)
                throw new LocationException(LocationError.NotFound, path, $"No folder to hold '{path}'.");
            if (mode == WriteMode.CreateNew && nodes.ContainsKey(path))
                throw new LocationException(LocationError.Conflict, path, $"'{path}' already exists.");
            return 0;
        });
        return new MemoryLocationWrite(this, host, path, mode, expected, host.KeepsPermissions ? permissions : null);
    }

    private sealed class MemoryLocationWrite(MemoryLocationSession session, MemoryLocationHost host, string path,
                                             WriteMode mode, LocationEntry? expected, UnixFileMode? bits) : ILocationWrite
    {
        private readonly MemoryStream _content = new();

        public Stream Content => _content;

        public async ValueTask CommitAsync(CancellationToken ct)
        {
            await session.HopAsync(ct);
            var stamp = host.NextStamp();
            host.With(nodes =>
            {
                nodes.TryGetValue(path, out var current);
                if (mode == WriteMode.CreateNew && current is not null)
                    throw new LocationException(LocationError.Conflict, path, $"'{path}' already exists.");
                if (expected is not null && (current is null || !EntryOf(path, current).IsSameVersion(expected)))
                    throw new LocationException(LocationError.Conflict, path, $"'{path}' changed since it was read.");
                byte[] bytes = mode == WriteMode.Append && current is not null
                    ? [.. current.Content, .. _content.ToArray()]
                    : _content.ToArray();
                // A file it makes is given the bits asked of it; one it replaces or adds to keeps its own.
                nodes[path] = new MemoryLocationHost.Node(IsDirectory: false, bytes, stamp, current is null ? bits : current.Mode);
                return 0;
            });
        }

        public ValueTask DisposeAsync()
        {
            _content.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    public async ValueTask MoveAsync(string from, string to, bool replace, CancellationToken ct)
    {
        await HopAsync(ct);
        host.With(nodes =>
        {
            if (!nodes.TryGetValue(from, out var source))
                throw new LocationException(LocationError.NotFound, from, $"Nothing is at '{from}'.");
            if (nodes.TryGetValue(to, out var target) && (!replace || source.IsDirectory || target.IsDirectory))
                throw new LocationException(LocationError.Conflict, to, $"'{to}' already exists.");

            var moving = nodes.Keys.Where(k => k == from || k.StartsWith(from + "/", StringComparison.Ordinal)).ToList();
            foreach (var key in moving)
            {
                var node = nodes[key];
                nodes.Remove(key);
                nodes[to + key[from.Length..]] = node;
            }
            return 0;
        });
    }

    public async ValueTask CopyWithinAsync(string from, string to, bool replace, CancellationToken ct)
    {
        if (!host.CopiesOnServer) throw new NotSupportedException("This host does not copy on its server.");
        await HopAsync(ct);
        host.With(nodes =>
        {
            if (!nodes.TryGetValue(from, out var source) || source.IsDirectory)
                throw new LocationException(LocationError.NotFound, from, $"No file is at '{from}'.");
            if (nodes.TryGetValue(to, out var replaced) && !replace)
                throw new LocationException(LocationError.Conflict, to, $"'{to}' already exists.");
            // A new copy has the source's bits; one over a file keeps that file's.
            nodes[to] = source with { Modified = host.NextStamp(), Mode = replaced is { IsDirectory: false } ? replaced.Mode : source.Mode };
            Interlocked.Increment(ref host.ServerCopies);
            return 0;
        });
    }

    public async ValueTask DeleteAsync(string path, bool recursive, CancellationToken ct)
    {
        await HopAsync(ct);
        host.With(nodes =>
        {
            if (!nodes.ContainsKey(path))
                throw new LocationException(LocationError.NotFound, path, $"Nothing is at '{path}'.");
            var below = nodes.Keys.Where(k => k.StartsWith(path + "/", StringComparison.Ordinal)).ToList();
            if (below.Count > 0 && !recursive)
                throw new LocationException(LocationError.Conflict, path, $"'{path}' still holds something.");
            foreach (var key in below) nodes.Remove(key);
            nodes.Remove(path);
            return 0;
        });
    }

    public async ValueTask CreateDirectoryAsync(string path, CancellationToken ct)
    {
        await HopAsync(ct);
        var stamp = host.NextStamp();
        host.With(nodes =>
        {
            var missing = new Stack<string>();
            for (var p = path; p != "/" && !nodes.ContainsKey(p); p = MemoryLocationHost.ParentOf(p)) missing.Push(p);
            if (nodes.TryGetValue(path, out var existing) && !existing.IsDirectory)
                throw new LocationException(LocationError.Conflict, path, $"A file is already at '{path}'.");
            while (missing.Count > 0) nodes[missing.Pop()] = new MemoryLocationHost.Node(IsDirectory: true, [], stamp);
            return 0;
        });
    }

    public async ValueTask<LocationSpace?> GetSpaceAsync(string path, CancellationToken ct)
    {
        await HopAsync(ct);
        return host.Space;
    }

    public ILocationWatch? Watch(string path, bool recursive) => null;

    public ILocationShell? Shell => host.Programs is null ? null : new MemoryLocationShell(host);

    public ValueTask DisposeAsync()
    {
        Interlocked.Increment(ref host.Disconnects);
        return ValueTask.CompletedTask;
    }
}

/// <summary>A memory host's programs: each run is recorded and answered by <see cref="MemoryLocationHost.Programs"/>, its
/// output reported line by line as a real backend reports it. It opens no terminal.</summary>
public sealed class MemoryLocationShell(MemoryLocationHost host) : ILocationShell
{
    public ValueTask<Nexaflow.IO.Common.Terminal.ITerminalTransport> LaunchAsync(Nexaflow.IO.Common.Terminal.TerminalLaunch launch, CancellationToken ct)
        => ValueTask.FromException<Nexaflow.IO.Common.Terminal.ITerminalTransport>(new NotSupportedException("A memory host opens no terminal."));

    public async ValueTask<ProgramExit> RunProgramAsync(ProgramRun run, IProgress<string>? lines, CancellationToken ct)
    {
        await Task.Delay(host.Latency, ct);
        host.Runs.Enqueue(run);
        bool folder = host.With(nodes => nodes.TryGetValue(run.WorkingDirectory, out var node) && node.IsDirectory);
        if (!folder) throw new LocationException(LocationError.NotFound, run.WorkingDirectory, $"{run.WorkingDirectory}: no such folder");

        var exit   = (host.Programs ?? throw new NotSupportedException("This memory host runs no programs."))(run);
        var output = new ProgramOutput(lines);
        output.Add(isError: false, System.Text.Encoding.UTF8.GetBytes(exit.Output));
        output.Add(isError: true, System.Text.Encoding.UTF8.GetBytes(exit.Errors));
        return output.Finish(exit.ExitCode);
    }
}
