using Nexaflow.IO.Common.Cloud;
using Nexaflow.IO.Common.Colour;
using Nexaflow.IO.Common.Listing;
using Nexaflow.IO.Common.Shell;

namespace Nexaflow.IO.Common;

/// <summary>
/// What IO.Common's process-wide parts read from the operating system — a real folder's rows (<see cref="VirtualFileSystem"/>),
/// the shell's type names, icons and sync statuses (<see cref="ShellFileIcons.Shared"/>, <see cref="ShellResourceIcons.Shared"/>,
/// <see cref="ShellCloudStatuses.Shared"/>), the known folders static code names as defaults, and the colour engine a document's colour
/// profiles are drawn through — bound once, as the process
/// starts, from <c>Nexaflow.IO.Native</c>'s
/// <c>NativeSystem.Bind()</c>. IO.Common names no OS itself, so it cannot make these; reading one before the binding is made
/// throws, naming the call that makes it.
/// </summary>
public static class NativeBinding
{
    private static Bound? _bound;

    /// <summary>Binds what the OS answers. The app does so once, before anything lists a folder or draws an icon.</summary>
    public static void Bind(IDirectoryLister listing, IFileTypeNames fileTypes, IShellIconSource shellIcons,
                            IShellResourceIconSource resourceIcons, ICloudStatusSource cloudStatuses, IKnownFolders knownFolders,
                            IColourEngine colourEngine)
                            => Volatile.Write(ref _bound, new Bound(listing, fileTypes, shellIcons, resourceIcons, cloudStatuses, knownFolders, colourEngine));

    /// <summary>True once <see cref="Bind"/> has been made.</summary>
    public static bool IsBound => Volatile.Read(ref _bound) is not null;

    /// <summary>A real folder's rows, as the OS lists them.</summary>
    public static IDirectoryLister Listing => Current.Listing;

    /// <summary>The OS's name for a kind of file, as its file manager's Type column shows it.</summary>
    public static IFileTypeNames FileTypes => Current.FileTypes;

    /// <summary>The shell's icon for a kind of file or for one file, and when it draws one of its own.</summary>
    public static IShellIconSource ShellIcons => Current.ShellIcons;

    /// <summary>Icons kept in a file's resources.</summary>
    public static IShellResourceIconSource ResourceIcons => Current.ResourceIcons;

    /// <summary>A sync provider's word on a file.</summary>
    public static ICloudStatusSource CloudStatuses => Current.CloudStatuses;

    /// <summary>Where the user's known folders are — read where a default place is named, as the ribbon's and a save's are.</summary>
    public static IKnownFolders KnownFolders => Current.KnownFolders;

    /// <summary>The system's colour engine, which a document's ICC profiles are drawn through.</summary>
    public static IColourEngine ColourEngine => Current.ColourEngine;

    private static Bound Current => Volatile.Read(ref _bound)
        ?? throw new InvalidOperationException(
            "Nothing has bound what the operating system answers: call NativeSystem.ForThisMachine().Bind() (Nexaflow.IO.Native) "
            + "as the process starts, before a folder is listed or an icon drawn.");

    private sealed record Bound(IDirectoryLister Listing, IFileTypeNames FileTypes, IShellIconSource ShellIcons,
                                IShellResourceIconSource ResourceIcons, ICloudStatusSource CloudStatuses, IKnownFolders KnownFolders,
                                IColourEngine ColourEngine);
}
