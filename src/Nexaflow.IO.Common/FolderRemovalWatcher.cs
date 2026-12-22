namespace Nexaflow.IO.Common;

/// <summary>
/// Hears of one folder being deleted or renamed, from the folder holding it: a folder's own watch says what changes in it, and
/// nothing dependable of its own going. <see cref="Removed"/> is raised on a thread-pool thread, and may be raised again for
/// the one removal.
/// </summary>
public sealed class FolderRemovalWatcher : IDisposable
{
    private readonly string _folder;
    private readonly FileSystemWatcher _watcher;

    /// <summary>The folder is no longer where it was.</summary>
    public event Action? Removed;

    /// <param name="folder">The folder's full path, without a trailing separator; a root is held by no folder and cannot be watched.</param>
    public FolderRemovalWatcher(string folder)
    {
        string? parent = Path.GetDirectoryName(folder);
        if (string.IsNullOrEmpty(parent)) throw new ArgumentException("A root is held by no folder.", nameof(folder));

        _folder  = folder;
        _watcher = new FileSystemWatcher(parent, Path.GetFileName(folder)) { NotifyFilter = NotifyFilters.DirectoryName };
        _watcher.Deleted += (_, _) => Removed?.Invoke();
        _watcher.Renamed += OnRenamed;
        _watcher.Error   += OnMissed;
    }

    /// <summary>Starts listening, once <see cref="Removed"/> has its handler; throws when the folder holding this one cannot be watched.</summary>
    public void Start() => _watcher.EnableRaisingEvents = true;

    public void Dispose() => _watcher.Dispose();

    /// <summary>A rename is told whichever of its two names is the folder's: only one away from it is a removal.</summary>
    private void OnRenamed(object sender, RenamedEventArgs e)
    {
        if (string.Equals(e.OldFullPath, _folder, StringComparison.OrdinalIgnoreCase)) Removed?.Invoke();
    }

    /// <summary>More changed beside the folder than the watch could hold, or the folder holding it went: the disk says whether it is there.</summary>
    private void OnMissed(object sender, ErrorEventArgs e)
    {
        if (!Directory.Exists(_folder)) Removed?.Invoke();
    }
}
