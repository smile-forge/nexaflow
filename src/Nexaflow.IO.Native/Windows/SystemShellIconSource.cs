using System.IO;
using System.Security;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Nexaflow.Icons;

using Nexaflow.IO.Common.Shell;
using Nexaflow.IO.Common;

namespace Nexaflow.IO.Native.Windows;

/// <summary>The shell itself, and the registry it decides from.</summary>
[SupportedOSPlatform("windows")]
public sealed class SystemShellIconSource : IShellIconSource, IShellResourceIconSource
{
    public int SmallIconPixels => ShellInterop.SmallIconPixels;

    public ShellIconPixels? TypeIcon(string extension, bool isFolder, ShellIconSize size) => ShellInterop.TypeIcon(extension, isFolder, size);

    public ShellIconPixels? PathIcon(string path, ShellIconSize size) => ShellInterop.PathIcon(path, size);

    public ShellIconPixels? ResourceIcon(ShellIconRef icon, int pixels) => ShellInterop.ResourceIcon(icon, pixels);

    /// <summary>
    /// As Explorer decides it: the extension's class names the file itself as its icon (<c>DefaultIcon</c> of <c>%1</c>), or
    /// registers an icon handler that draws each file — on the extension, its ProgID, or its system file association.
    /// </summary>
    public bool DrawsItsOwnIcon(string extension)
    {
        if (extension.Length == 0) return false;
        try
        {
            return DrawsEachItem(extension)
                || (ProgIdOf(extension) is { Length: > 0 } progId && DrawsEachItem(progId))
                || HasIconHandler($@"SystemFileAssociations\{extension}");
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    /// <summary>A desktop.ini only takes effect on a folder marked read-only or system, which is how Explorer tells them apart.</summary>
    [LocalDiskOnly("a folder Windows customises with a desktop.ini, which only a folder on this disk has")]
    public bool IsCustomizedFolder(string path)
    {
        try { return (File.GetAttributes(path) & (FileAttributes.ReadOnly | FileAttributes.System)) != 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static bool DrawsEachItem(string className) => DefaultIconIsTheFile(className) || HasIconHandler(className);

    private static bool DefaultIconIsTheFile(string className)
    {
        using var key = Registry.ClassesRoot.OpenSubKey(className + @"\DefaultIcon");
        return key?.GetValue(null) is string icon && icon.Trim().Trim('"') == "%1";
    }

    private static bool HasIconHandler(string className)
    {
        using var key = Registry.ClassesRoot.OpenSubKey(className + @"\shellex\IconHandler");
        return key is not null;
    }

    private static string? ProgIdOf(string extension)
    {
        using var key = Registry.ClassesRoot.OpenSubKey(extension);
        return key?.GetValue(null) as string;
    }
}
