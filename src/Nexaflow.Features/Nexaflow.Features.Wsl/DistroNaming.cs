using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl;

/// <summary>What a distro is called where the page names it — its tab, its header — read from the file system without the network.</summary>
internal static class DistroNaming
{
    /// <summary>The name of the distro <paramref name="folder"/> is in, as This PC shows it (<c>Ubuntu</c>); the page's own title when
    /// the folder names none.</summary>
    public static string Of(IVirtualFileSystem files, string? folder)
        => !string.IsNullOrEmpty(folder) && files.GetBreadcrumbs(folder) is [var root, ..] && files.GetDisplayName(root.Path) is { Length: > 0 } name
            ? name
            : Str.Get("Wsl.Page.Title");

    /// <summary>The root of the distro <paramref name="folder"/> is in (<c>::wsl-ubuntu</c>); the folder itself when the file system names
    /// no root above it.</summary>
    public static string RootOf(IVirtualFileSystem files, string? folder)
        => string.IsNullOrEmpty(folder) ? string.Empty
         : files.GetBreadcrumbs(folder) is [var root, ..] ? root.Path
         : folder;
}
