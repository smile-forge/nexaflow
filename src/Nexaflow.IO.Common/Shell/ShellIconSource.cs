using Nexaflow.Icons;

namespace Nexaflow.IO.Common.Shell;

/// <summary>
/// Where <see cref="ShellFileIcons"/> gets its icons and its decisions from — the OS's shell (<c>Nexaflow.IO.Native</c>, bound
/// through <see cref="NativeBinding"/>), or a test's stand-in.
/// </summary>
public interface IShellIconSource
{
    /// <summary>The icon every file ending <paramref name="extension"/> shares, or every plain folder's.</summary>
    ShellIconPixels? TypeIcon(string extension, bool isFolder, ShellIconSize size);

    /// <summary>The icon of the one file or folder at <paramref name="path"/>. Reads the disk.</summary>
    ShellIconPixels? PathIcon(string path, ShellIconSize size);

    /// <summary>Whether each file ending <paramref name="extension"/> draws an icon of its own — a program, a shortcut, an icon file.</summary>
    bool DrawsItsOwnIcon(string extension);

    /// <summary>Whether the folder at <paramref name="path"/> is customised (a desktop.ini), so it may wear an icon of its own. Reads the disk.</summary>
    bool IsCustomizedFolder(string path);

    /// <summary>The edge, in pixels, of the OS's small icons; anything drawn larger is asked for at its large size.</summary>
    int SmallIconPixels { get; }
}

/// <summary>Draws the icons kept in a file's resources (<see cref="ShellIconRef"/>) for <see cref="ShellResourceIcons"/>.</summary>
public interface IShellResourceIconSource
{
    /// <summary>The icon <paramref name="icon"/> names, <paramref name="pixels"/> wide; null when the file holds no such icon.</summary>
    ShellIconPixels? ResourceIcon(ShellIconRef icon, int pixels);
}

/// <summary>The OS's name for a kind of file — "Text Document", "File folder" — as its file manager's Type column shows it.</summary>
public interface IFileTypeNames
{
    /// <summary>
    /// The type name of files ending <paramref name="extension"/> (with its dot, or empty for none), or of a folder. Where the
    /// OS gives no name, the extension itself in capitals, so the column still tells the rows apart.
    /// </summary>
    string NameFor(string extension, bool isFolder);
}
