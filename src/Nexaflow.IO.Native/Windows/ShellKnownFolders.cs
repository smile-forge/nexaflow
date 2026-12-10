using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Nexaflow.IO.Common.Shell;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// Known folders as Windows resolves them, through SHGetKnownFolderPath, which honours folder redirection (the overrides under
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders</c>).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class ShellKnownFolders : IKnownFolders
{
    public string PathOf(KnownFolderKind kind)
    {
        var id = IdOf(kind);
        nint path = nint.Zero;
        try
        {
            SHGetKnownFolderPath(id, 0, nint.Zero, out path);
            return Marshal.PtrToStringUni(path) ?? Fallback(kind);
        }
        catch
        {
            return Fallback(kind);
        }
        finally
        {
            if (path != nint.Zero) Marshal.FreeCoTaskMem(path);
        }
    }

    /// <summary>The shell's FOLDERID for <paramref name="kind"/>.</summary>
    private static Guid IdOf(KnownFolderKind kind) => kind switch
    {
        KnownFolderKind.Desktop   => new("B4BFCC3A-DB2C-424C-B029-7FE99A87C641"),
        KnownFolderKind.Documents => new("FDD39AD0-238F-46AF-ADB4-6C85480369C7"),
        KnownFolderKind.Downloads => new("374DE290-123F-4565-9164-39C4925E467B"),
        KnownFolderKind.Music     => new("4BD8D571-6D19-48D3-BE97-422220080E43"),
        KnownFolderKind.Pictures  => new("33E28130-4E1E-4676-835A-98395C3BC3BB"),
        KnownFolderKind.Videos    => new("18989B1D-99B5-455B-841C-AB7C74E4DDFC"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    /// <summary>Where .NET says the folder is, should the shell not answer.</summary>
    private static string Fallback(KnownFolderKind kind) => Environment.GetFolderPath(kind switch
    {
        KnownFolderKind.Desktop   => Environment.SpecialFolder.Desktop,
        KnownFolderKind.Documents => Environment.SpecialFolder.MyDocuments,
        KnownFolderKind.Music     => Environment.SpecialFolder.MyMusic,
        KnownFolderKind.Pictures  => Environment.SpecialFolder.MyPictures,
        KnownFolderKind.Videos    => Environment.SpecialFolder.MyVideos,
        _                         => Environment.SpecialFolder.UserProfile,
    });

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
    private static extern void SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint dwFlags, nint hToken, out nint ppszPath);
}
