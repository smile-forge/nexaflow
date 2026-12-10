using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common.Listing;

namespace Nexaflow.Session.Services;

/// <summary>
/// Folders watched as the OS's file manager watches them (<see cref="IFolderChangeNotices"/>), each told to its views settled:
/// each folder is listened to once, however many views watch it, and a burst of changes reaches each view as one
/// <see cref="FolderChange"/> a quiet moment later. The listening is made and ended on the UI thread, whose message loop the OS
/// delivers its notices through. Nothing in it is a UI toolkit's or an OS's.
/// </summary>
/// <param name="ui">The UI thread, which the OS's notices arrive on and whose timers settle them.</param>
/// <param name="notices">How the OS tells of a folder's changes.</param>
internal sealed class SettledFolderWatcher(IUiThread ui, IFolderChangeNotices notices) : IFolderWatcher
{
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);

    private readonly Dictionary<string, Folder> _folders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Watches the folder at <paramref name="path"/> — its own entries, not its subfolders' — until the returned handle is
    /// disposed. A folder the OS cannot watch gives a handle that never fires.
    /// </summary>
    public IDisposable Watch(string path, Action<FolderChange> onChanged)
    {
        string folderPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if (!_folders.TryGetValue(folderPath, out var folder))
        {
            folder = Folder.Listen(folderPath, notices, ui);
            if (folder is null) return new Subscription(this, null, onChanged);
            _folders[folderPath] = folder;
        }

        var subscription = new Subscription(this, folder, onChanged);
        folder.Subscribers.Add(subscription);
        return subscription;
    }

    public void Dispose()
    {
        foreach (var folder in _folders.Values) folder.Unlisten();
        _folders.Clear();
    }

    private void Unwatch(Folder folder, Subscription subscription)
    {
        folder.Subscribers.Remove(subscription);
        if (folder.Subscribers.Count > 0) return;
        folder.Unlisten();
        _folders.Remove(folder.Path);
    }

    /// <summary>One folder listened to, the views watching it, and what changed since they were last told.</summary>
    private sealed class Folder
    {
        private readonly IUiThread _ui;
        private readonly IUiTimer _settle;
        private readonly HashSet<string> _changed = new(StringComparer.OrdinalIgnoreCase);
        private IDisposable? _listening;
        private bool _whole;

        public string Path { get; }
        public List<Subscription> Subscribers { get; } = [];

        private Folder(string path, IUiThread ui)
        {
            Path    = path;
            _ui     = ui;
            _settle = ui.CreateTimer(Quiet, Flush, UiTimerPriority.Background, once: true);
        }

        public static Folder? Listen(string path, IFolderChangeNotices notices, IUiThread ui)
        {
            var folder = new Folder(path, ui);
            folder._listening = ui.Run(() => notices.Listen(path, folder.Noted));
            if (folder._listening is not null) return folder;

            folder._settle.Dispose();
            return null;
        }

        /// <summary>A change the OS named: the folder itself changed whole, or one of its entries.</summary>
        private void Noted(string changed)
        {
            if (string.Equals(changed, Path, StringComparison.OrdinalIgnoreCase)) _whole = true;
            else _changed.Add(changed);
            _settle.Restart();
        }

        public void Unlisten()
        {
            _settle.Dispose();
            if (_listening is { } listening) _ui.Run(listening.Dispose);
            _listening = null;
        }

        private void Flush()
        {
            var change = new FolderChange(new HashSet<string>(_changed, StringComparer.OrdinalIgnoreCase), _whole);
            _changed.Clear();
            _whole = false;
            foreach (var subscriber in Subscribers.ToArray()) subscriber.Raise(change);
        }
    }

    private sealed class Subscription(SettledFolderWatcher owner, Folder? folder, Action<FolderChange> onChanged) : IDisposable
    {
        private bool _disposed;

        public void Raise(FolderChange change)
        {
            if (!_disposed) onChanged(change);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (folder is not null) owner.Unwatch(folder, this);
        }
    }
}
