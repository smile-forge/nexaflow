using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Listing;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// Folders heard as Explorer hears them: through the shell's change notifications, which carry both what the file system reports
/// (a file made, deleted, renamed, its attributes changed — a placeholder downloaded or freed) and what software tells the shell
/// about a file the file system knows nothing of, as a sync provider does when a file's sync state moves. One message-only window
/// (<see cref="MessageWindow"/>), made on the thread of the first <see cref="Listen"/> and closed when the last listening ends,
/// receives them all and hands each to the listenings it names. That a folder listened to has itself gone, the file system says
/// (<see cref="FolderRemovalWatcher"/>), through the same window.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ShellChangeNotices : IFolderChangeNotices
{
    private const int ChangeMessage = 0x8000 + 0x31;   // WM_APP + n, private to this window
    private const int RemovedMessage = ChangeMessage + 1;   // a folder listened to has gone: its registration
    private const int Sources = 0x0001 | 0x0002 | 0x8000;   // SHCNRF_InterruptLevel | SHCNRF_ShellLevel | SHCNRF_NewDelivery

    /// <summary>RENAMEITEM, CREATE, DELETE, MKDIR, RMDIR, ATTRIBUTES, UPDATEDIR, UPDATEITEM, RENAMEFOLDER.</summary>
    private const int Events = 0x0001 | 0x0002 | 0x0004 | 0x0008 | 0x0010 | 0x0800 | 0x1000 | 0x2000 | 0x20000;

    private readonly Dictionary<string, List<Listening>> _byFolder = new(StringComparer.OrdinalIgnoreCase);
    private MessageWindow? _window;

    public IDisposable? Listen(string folder, Action<string> noted)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        if (SHParseDisplayName(folder, IntPtr.Zero, out IntPtr item, 0, out _) != 0 || item == IntPtr.Zero) return null;

        _window ??= new MessageWindow("Nexaflow folder changes", OnMessage);
        var entry = new ChangeNotifyEntry { Item = item, Recursive = false };
        uint registration = SHChangeNotifyRegister(_window.Handle, Sources, Events, ChangeMessage, 1, ref entry);
        if (registration == 0)
        {
            ILFree(item);
            CloseWhenIdle();
            return null;
        }

        var listening = new Listening(this, folder, item, registration, ListenForRemoval(folder, _window.Handle, registration), noted);
        if (!_byFolder.TryGetValue(folder, out var listenings)) _byFolder[folder] = listenings = [];
        listenings.Add(listening);
        return listening;
    }

    /// <summary>
    /// Listens for the folder itself going, which the shell tells of only by chance: a registration on a folder hears of its
    /// entries, and its own removal is an event of the folder holding it. The word comes on another thread, so it is sent to the
    /// window without waiting — sent, not posted, since a thread that waits without a message loop is still given what is sent.
    /// Null for a root, and where the folder holding it cannot be watched.
    /// </summary>
    private static FolderRemovalWatcher? ListenForRemoval(string folder, IntPtr window, uint registration)
    {
        if (Path.GetDirectoryName(folder) is null) return null;
        FolderRemovalWatcher? removal = null;
        try
        {
            removal = new FolderRemovalWatcher(folder);
            removal.Removed += () => SendNotifyMessageW(window, RemovedMessage, (IntPtr)registration, IntPtr.Zero);
            removal.Start();
            return removal;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            removal?.Dispose();
            return null;
        }
    }

    private void Stop(Listening listening)
    {
        listening.Removal?.Dispose();
        SHChangeNotifyDeregister(listening.Registration);
        ILFree(listening.Item);
        if (_byFolder.TryGetValue(listening.Folder, out var listenings) && listenings.Remove(listening) && listenings.Count == 0)
            _byFolder.Remove(listening.Folder);
        CloseWhenIdle();
    }

    /// <summary>Closes the window once nothing listens, so the next listening makes it on the thread that asks.</summary>
    private void CloseWhenIdle()
    {
        if (_byFolder.Count > 0 || _window is null) return;
        _window.Dispose();
        _window = null;
    }

    private bool OnMessage(int message, IntPtr wParam, IntPtr lParam)
    {
        if (message == RemovedMessage)
        {
            NoteRemoved((uint)wParam.ToInt64());
            return true;
        }
        if (message != ChangeMessage) return false;

        IntPtr locked = SHChangeNotification_Lock(wParam, (uint)lParam.ToInt64(), out IntPtr items, out _);
        if (locked == IntPtr.Zero) return true;

        // A notification names one item, or two for a rename (old, new).
        string? first, second;
        try
        {
            first  = PathOf(Marshal.ReadIntPtr(items));
            second = PathOf(Marshal.ReadIntPtr(items, IntPtr.Size));
        }
        finally { SHChangeNotification_Unlock(locked); }

        Note(first);
        Note(second);
        return true;
    }

    /// <summary>Tells whoever listens to <paramref name="path"/> itself, and whoever listens to the folder holding it.</summary>
    private void Note(string? path)
    {
        if (string.IsNullOrEmpty(path)) return;
        path = Path.TrimEndingDirectorySeparator(path);

        if (_byFolder.TryGetValue(path, out var itself))
            foreach (var listening in itself.ToArray()) listening.Noted(path);
        if (Path.GetDirectoryName(path) is { } parent && _byFolder.TryGetValue(parent, out var holder))
            foreach (var listening in holder.ToArray()) listening.Noted(path);
    }

    /// <summary>Tells the listening with <paramref name="registration"/>, unless it was let go meanwhile, that its folder has gone.</summary>
    private void NoteRemoved(uint registration)
    {
        var listening = _byFolder.Values.SelectMany(listenings => listenings).FirstOrDefault(l => l.Registration == registration);
        listening?.Noted(listening.Folder);
    }

    private static string? PathOf(IntPtr item)
    {
        if (item == IntPtr.Zero) return null;
        var buffer = new char[32768];
        return SHGetPathFromIDListEx(item, buffer, (uint)buffer.Length, 0) ? new string(buffer, 0, Array.IndexOf(buffer, '\0')) : null;
    }

    /// <summary>One folder's registration with the shell, the watch for its own removal, and who is told of both.</summary>
    private sealed class Listening(ShellChangeNotices owner, string folder, IntPtr item, uint registration, FolderRemovalWatcher? removal, Action<string> noted) : IDisposable
    {
        private bool _stopped;

        public string Folder => folder;
        public IntPtr Item => item;
        public uint Registration => registration;
        public FolderRemovalWatcher? Removal => removal;

        public void Noted(string path)
        {
            if (!_stopped) noted(path);
        }

        public void Dispose()
        {
            if (_stopped) return;
            _stopped = true;
            owner.Stop(this);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ChangeNotifyEntry
    {
        public IntPtr Item;
        [MarshalAs(UnmanagedType.Bool)] public bool Recursive;
    }

    [DllImport("shell32.dll")]
    private static extern uint SHChangeNotifyRegister(IntPtr window, int sources, int events, int message, int entryCount, ref ChangeNotifyEntry entries);

    [DllImport("shell32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SHChangeNotifyDeregister(uint registration);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHChangeNotification_Lock(IntPtr change, uint processId, out IntPtr items, out int eventId);

    [DllImport("shell32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SHChangeNotification_Unlock(IntPtr locked);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr item, uint attributesWanted, out uint attributes);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SHGetPathFromIDListEx(IntPtr item, [Out] char[] path, uint length, int options);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr item);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendNotifyMessageW(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
