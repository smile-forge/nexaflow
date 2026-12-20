namespace Nexaflow.Icons;

/// <summary>
/// Where a file's or a folder's shell icon is asked for: answered at once from what is in hand, with a better icon handed back
/// later on the asking thread. A control asks while it is drawn, so a request never touches the disk or the shell.
/// </summary>
public interface IShellFileIcons
{
    /// <summary>The size the shell draws at for an icon <paramref name="pixels"/> wide on screen.</summary>
    ShellIconSize SizeFor(double pixels);

    /// <summary>
    /// The icon for <paramref name="query"/>, as far as it is known now. When a better one is to come it is handed to
    /// <paramref name="arrived"/> on <paramref name="thread"/>, unless the returned ticket is disposed first.
    /// </summary>
    ShellIconLookup Request(FileIconQuery query, IAnswerThread thread, Action<ShellIconPixels> arrived);
}
