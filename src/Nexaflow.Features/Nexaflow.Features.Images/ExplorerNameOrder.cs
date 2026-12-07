using System.Runtime.InteropServices;

namespace Nexaflow.Features.Images;

/// <summary>
/// File names in the order File Explorer lists them by name: a run of digits read as the number it is, so IMG_2 comes before
/// IMG_10, and case ignored. It is Windows' own comparison, so a folder of pictures is stepped through in the order its reader
/// already sees it in.
/// </summary>
public sealed partial class ExplorerNameOrder : IComparer<string>
{
    public static ExplorerNameOrder Instance { get; } = new();

    private ExplorerNameOrder() { }

    public int Compare(string? x, string? y) => (x, y) switch
    {
        (null, null) => 0,
        (null, _)    => -1,
        (_, null)    => 1,
        _            => StrCmpLogicalW(x, y),
    };

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int StrCmpLogicalW(string x, string y);
}
