using System.Threading.Channels;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl.Models;

/// <summary>Where a folder sync stands.</summary>
public enum FolderSyncState
{
    /// <summary>Comparing the two folders, before it watches.</summary>
    Comparing,

    /// <summary>Up to date, watching the source for what changes.</summary>
    Watching,

    /// <summary>Copying what changed.</summary>
    Copying,

    /// <summary>Held: kept, not run.</summary>
    Paused,

    /// <summary>Stopped by what went wrong, which it says.</summary>
    Failed,
}

/// <summary>
/// One folder kept in sync, one way (<see cref="FolderSyncRule"/>), through the runtime's file system — so a distro's files are written
/// through the distro and keep Linux's permissions. It compares the two folders first, copying what is missing or newer at the source and,
/// when asked, deleting what the source no longer has; then it watches the source, folder and all below it, and copies each change once
/// the changes settle — or, where the source cannot be watched, compares again now and then. What it says of itself — its state and its
/// summary — changes on the UI thread, for the pages showing it.
/// </summary>
public sealed partial class FolderSync : ObservableObject, IDisposable
{
    /// <summary>How long changes are left to settle before they are copied: a save is often several writes.</summary>
    internal static TimeSpan Settle { get; set; } = TimeSpan.FromSeconds(1);

    /// <summary>How often a source that cannot be watched is compared again.</summary>
    internal static TimeSpan Poll { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>How much newer the source must be to be copied: file systems keep times to different grains.</summary>
    private static readonly TimeSpan TimeGrain = TimeSpan.FromSeconds(2);

    private readonly IVirtualFileSystem _files;
    private readonly IShellServices _shell;
    private readonly Func<string, string> _shownDistroPath;
    private CancellationTokenSource? _running;
    private Task _loop = Task.CompletedTask;

    /// <param name="shownDistroPath">A distro path as Linux names it (<c>/home/adam/src</c>), for what the person reads.</param>
    internal FolderSync(FolderSyncRule rule, IVirtualFileSystem files, IShellServices shell, Func<string, string> shownDistroPath)
    {
        Rule             = rule;
        _files           = files;
        _shell           = shell;
        _shownDistroPath = shownDistroPath;
        _state           = rule.Paused ? FolderSyncState.Paused : FolderSyncState.Comparing;
    }

    /// <summary>What it keeps in sync. Replaced as a whole when the rule is edited, which restarts it.</summary>
    public FolderSyncRule Rule { get; private set; }

    /// <summary>The distro's folder as Linux names it.</summary>
    public string ShownDistroFolder => _shownDistroPath(Rule.DistroFolder);

    /// <summary>The arrow between the two folders: which way they are copied.</summary>
    public string Arrow => Rule.Direction == SyncDirection.ToDistro ? "→" : "←";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsPaused), nameof(IsActive))]
    private FolderSyncState _state;

    /// <summary>What it is doing, or last did, in a few words.</summary>
    [ObservableProperty] private string _summary = string.Empty;

    /// <summary>How many files it has copied since it started.</summary>
    [ObservableProperty] private int _filesCopied;

    public bool IsPaused => State == FolderSyncState.Paused;

    /// <summary>Whether it is running — comparing, watching or copying.</summary>
    public bool IsActive => State is FolderSyncState.Comparing or FolderSyncState.Watching or FolderSyncState.Copying;

    /// <summary>Starts it, unless its rule holds it.</summary>
    public void Start()
    {
        if (_running is not null) return;
        if (Rule.Paused)
        {
            Say(FolderSyncState.Paused, Str.Get("Wsl.Sync.Paused"));
            return;
        }
        _running = new CancellationTokenSource();
        _loop    = Task.Run(() => RunAsync(_running.Token));
    }

    /// <summary>Stops it; what it has copied stays.</summary>
    public void Stop()
    {
        if (_running is not { } running) return;
        _running = null;
        running.Cancel();
        _ = _loop.ContinueWith(_ => running.Dispose(), TaskScheduler.Default);
    }

    /// <summary>The rule as edited: it is stopped, takes the rule, and starts again where it is held.</summary>
    internal void Replace(FolderSyncRule rule)
    {
        bool wasRunning = _running is not null || IsPaused;
        Stop();
        Rule = rule;
        OnPropertyChanged(nameof(Rule));
        OnPropertyChanged(nameof(ShownDistroFolder));
        OnPropertyChanged(nameof(Arrow));
        if (wasRunning) Start();
    }

    /// <summary>Runs to the end of its watch — the compare, then each settled change — until it is stopped.</summary>
    internal async Task RunAsync(CancellationToken stop)
    {
        var filter  = new SyncFilter(Rule.Include, Rule.Exclude);
        var changes = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
        ILocationWatch? watch = null;
        try
        {
            Say(FolderSyncState.Comparing, Str.Get("Wsl.Sync.Comparing"));
            await _files.CreateDirectoryAsync(Rule.Destination, stop);
            await ReconcileAsync([Rule.Source], filter, stop);
            SayUpToDate();

            watch = await _files.WatchChangesAsync(Rule.Source, recursive: true, stop);
            if (watch is not null) watch.Changed += path => changes.Writer.TryWrite(path);

            while (!stop.IsCancellationRequested)
            {
                var changed = new HashSet<string>(StringComparer.Ordinal);
                if (watch is null)
                {
                    await Task.Delay(Poll, stop);
                    changed.Add(Rule.Source);
                }
                else
                {
                    changed.Add(await changes.Reader.ReadAsync(stop));
                    await Task.Delay(Settle, stop);
                    while (changes.Reader.TryRead(out var more)) changed.Add(more);
                }
                // What one change could not copy — a file held open, say — is said, and the watch goes on: the next change retries it.
                try
                {
                    await ReconcileAsync(Narrowest(changed), filter, stop);
                    SayUpToDate();
                }
                catch (Exception failed) when (failed is not OperationCanceledException)
                {
                    Say(FolderSyncState.Failed, Str.Format("Wsl.Sync.FailedFormat", failed.Message));
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception failed)
        {
            Say(FolderSyncState.Failed, Str.Format("Wsl.Sync.FailedFormat", failed.Message));
        }
        finally
        {
            watch?.Dispose();
        }
    }

    /// <summary>The paths to look at again: a folder whose parent changed too is covered by it, and a change the watch could not place
    /// is the whole source.</summary>
    private IReadOnlyList<string> Narrowest(HashSet<string> changed)
    {
        if (changed.Contains(Rule.Source) || changed.Any(path => RelativeParts(path) is null)) return [Rule.Source];
        return [.. changed.Where(path => !changed.Any(other => other != path && IsUnder(path, other)))];
    }

    /// <summary>
    /// Brings the destination up to what the source holds at <paramref name="paths"/>: each file missing there, or newer at the source,
    /// copied in one run; each folder walked whole; and, when the rule says, what the source no longer has deleted.
    /// </summary>
    internal async Task ReconcileAsync(IReadOnlyList<string> paths, SyncFilter filter, CancellationToken stop)
    {
        var copies  = new List<TransferItem>();
        var deletes = new List<string>();
        foreach (var path in paths)
        {
            if (RelativeParts(path) is not { } parts) continue;
            var relative    = string.Join('/', parts);
            var destination = DestinationOf(parts);
            if (parts.Count > 0 && filter.Excludes(relative)) continue;

            var entry = parts.Count == 0 ? new LocationEntry(string.Empty, true, 0, default) : await _files.GetEntryAsync(path, stop);
            if (entry is null)
            {
                if (Rule.MirrorDeletes && await _files.ExistsAsync(destination, stop)) deletes.Add(destination);
            }
            else if (entry.IsDirectory) await CompareFolderAsync(path, destination, relative, filter, copies, deletes, stop);
            else if (filter.Copies(relative) && await NeedsCopyAsync(entry, destination, stop)) copies.Add(new TransferItem(path, destination));
        }

        if (copies.Count == 0 && deletes.Count == 0) return;
        Say(FolderSyncState.Copying, Str.Format("Wsl.Sync.CopyingFormat", copies.Count + deletes.Count));

        foreach (var gone in deletes) await _files.DeleteAsync(gone, recursive: true, stop);
        if (copies.Count == 0) return;

        var request = new FileTransferRequest(TransferKind.Copy, copies, ConflictPolicy.Overwrite) { FileSystem = _files };
        var result  = await FileTransferEngine.RunAsync(request, scan: null, progress: null, prompt: null, stop);
        stop.ThrowIfCancellationRequested();
        var copied = copies.Count - result.Failures.Count;
        await _shell.RunOnUiAsync(() => FilesCopied += copied);
        if (result.Failures is [var first, ..])
            throw new IOException(Str.Format("Wsl.Sync.NotCopiedFormat", result.Failures.Count, first.Message));
    }

    /// <summary>Walks one folder of the source against its counterpart, deeper folders included.</summary>
    private async Task CompareFolderAsync(string source, string destination, string relative, SyncFilter filter,
                                          List<TransferItem> copies, List<string> deletes, CancellationToken stop)
    {
        var there = new Dictionary<string, (LocationEntry Entry, string Path)>(StringComparer.Ordinal);
        if (await _files.ExistsAsync(destination, stop))
            await foreach (var entry in _files.EnumerateAsync(destination, stop))
            {
                var path = _files.ChildPath(destination, entry.Name);
                there[_files.GetDisplayName(path)] = (entry, path);
            }
        else await _files.CreateDirectoryAsync(destination, stop);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        await foreach (var entry in _files.EnumerateAsync(source, stop))
        {
            var path  = _files.ChildPath(source, entry.Name);
            var name  = _files.GetDisplayName(path);
            var child = relative.Length == 0 ? name : $"{relative}/{name}";
            seen.Add(name);
            if (filter.Excludes(child) || entry.IsSymlink) continue;

            var counterpart = there.TryGetValue(name, out var found) ? found.Path : _files.ChildPath(destination, name);
            if (entry.IsDirectory)
                await CompareFolderAsync(path, counterpart, child, filter, copies, deletes, stop);
            else if (filter.Copies(child) && (found.Entry is null || IsNewer(entry, found.Entry)))
                copies.Add(new TransferItem(path, counterpart));
        }

        if (!Rule.MirrorDeletes) return;
        foreach (var (name, (entry, path)) in there)
        {
            var child = relative.Length == 0 ? name : $"{relative}/{name}";
            if (!seen.Contains(name) && !filter.Excludes(child)) deletes.Add(path);
        }
    }

    private async Task<bool> NeedsCopyAsync(LocationEntry source, string destination, CancellationToken stop)
        => await _files.GetEntryAsync(destination, stop) is not { } there || IsNewer(source, there);

    /// <summary>Whether the source's file differs from the destination's in a way worth a copy: another size, or a later change.</summary>
    private static bool IsNewer(LocationEntry source, LocationEntry destination)
        => source.Size != destination.Size || Utc(source.Modified) > Utc(destination.Modified) + TimeGrain;

    private static DateTime Utc(DateTime time) => time.Kind == DateTimeKind.Utc ? time : time.ToUniversalTime();

    /// <summary>The names from the source folder down to <paramref name="path"/> — none for the source itself; null for a path outside it.</summary>
    private IReadOnlyList<string>? RelativeParts(string path)
    {
        var root = Rule.Source.TrimEnd('\\', '/');
        if (string.Equals(path.TrimEnd('\\', '/'), root, StringComparison.OrdinalIgnoreCase)) return [];
        if (!IsUnder(path, root)) return null;

        var parts = new List<string>();
        for (var at = path; !string.Equals(at.TrimEnd('\\', '/'), root, StringComparison.OrdinalIgnoreCase);)
        {
            parts.Insert(0, _files.GetDisplayName(at));
            if (_files.GetParentPath(at) is not { } parent) return null;
            at = parent;
        }
        return parts;
    }

    /// <summary>Where the source's <paramref name="parts"/> land at the destination, each name as the destination writes it.</summary>
    private string DestinationOf(IReadOnlyList<string> parts)
        => parts.Aggregate(Rule.Destination, (folder, name) => _files.ChildPath(folder, name));

    private static bool IsUnder(string path, string folder)
        => path.Length > folder.Length + 1 && path.StartsWith(folder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)
           && path[folder.TrimEnd('\\', '/').Length] is '\\' or '/';

    private void SayUpToDate()
        => Say(FolderSyncState.Watching, Str.Format("Wsl.Sync.UpToDateFormat", DateTime.Now.ToShortTimeString()));

    private void Say(FolderSyncState state, string summary) => _ = _shell.RunOnUiAsync(() =>
    {
        State   = state;
        Summary = summary;
    });

    public void Dispose() => Stop();
}
