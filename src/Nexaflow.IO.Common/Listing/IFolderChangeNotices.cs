namespace Nexaflow.IO.Common.Listing;

/// <summary>
/// Changes in folders as the OS's file manager hears of them — a file made, renamed or deleted by any program, a synced file's
/// state moving — each as it comes, unsettled. What settles a burst into one change and tells the views is the session's.
/// </summary>
public interface IFolderChangeNotices
{
    /// <summary>
    /// Hears of changes to the entries of the folder at <paramref name="folder"/>, not its subfolders', until the result is
    /// disposed; null when the OS cannot watch it. <paramref name="noted"/> is given each path a change names — an entry of the
    /// folder, or the folder itself, as when it is deleted or renamed — on the calling thread, whose message loop the OS's
    /// notices arrive through. Listen and dispose on that one thread.
    /// </summary>
    IDisposable? Listen(string folder, Action<string> noted);
}
