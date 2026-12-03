using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// The Avalonia picture of an icon the shell drew. Made once per <see cref="ShellIconPixels"/> and kept beside it for as long as
/// the shell's caches keep the pixels, so a row asking again is handed the same picture rather than a new copy.
/// </summary>
public static class ShellIconBitmaps
{
    private static readonly ConditionalWeakTable<ShellIconPixels, Bitmap> Made = new();

    /// <summary>The picture of <paramref name="icon"/> — its own copy of the pixels, never changed, so drawable from any thread.</summary>
    public static Bitmap Of(ShellIconPixels icon) => Made.GetValue(icon, static pixels =>
    {
        // The shell's pixels are premultiplied BGRA, four bytes to a pixel; the bitmap copies them while they are pinned.
        var pinned = GCHandle.Alloc(pixels.Pixels, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, pinned.AddrOfPinnedObject(),
                              new PixelSize(pixels.Width, pixels.Height), new Vector(96, 96), pixels.Stride);
        }
        finally
        {
            pinned.Free();
        }
    });
}
