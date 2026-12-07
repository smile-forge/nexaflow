using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Features.Images.Editing.Rendering;

namespace Nexaflow.Features.Images.Editing.Screen;

/// <summary>
/// Where the frame on screen clips, as two masks the canvas tints over the picture — its shadows' and its highlights' —
/// written on the UI thread from what a <see cref="ToneReader"/> marked, into bitmaps replaced only when the frame's size
/// changes: opaque where its end's mark is set, clear elsewhere. The masks carry no colour of their own; the canvas fills
/// them with the theme's.
/// </summary>
public sealed class ClipMaskBitmaps
{
    /// <summary>Opaque where the shadows clip.</summary>
    public WriteableBitmap? Shadows { get; private set; }

    /// <summary>Opaque where the highlights clip.</summary>
    public WriteableBitmap? Highlights { get; private set; }

    /// <summary>Writes the ends <paramref name="clipped"/> marked; true when the bitmaps are new ones.</summary>
    public bool Write(ClippedPixels clipped)
    {
        bool replaced = Shadows is null || Shadows.PixelSize.Width != clipped.Width || Shadows.PixelSize.Height != clipped.Height;
        if (replaced)
        {
            var size = new PixelSize(clipped.Width, clipped.Height);
            Shadows = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            Highlights = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        }
        if (clipped.Ends.HasFlag(ClipEnds.Shadows)) Mark(Shadows!, clipped, ClippedPixels.Shadow);
        if (clipped.Ends.HasFlag(ClipEnds.Highlights)) Mark(Highlights!, clipped, ClippedPixels.Highlight);
        return replaced;
    }

    /// <summary>Each pixel of <paramref name="mask"/> opaque black where its marks have <paramref name="mark"/> set, clear elsewhere.</summary>
    private static unsafe void Mark(WriteableBitmap mask, ClippedPixels clipped, byte mark)
    {
        using var target = mask.Lock();
        for (int y = 0; y < clipped.Height; y++)
        {
            var row = new Span<uint>((byte*)target.Address + y * target.RowBytes, clipped.Width);
            var marks = clipped.Marks.AsSpan(y * clipped.Width, clipped.Width);
            for (int x = 0; x < row.Length; x++) row[x] = (marks[x] & mark) != 0 ? 0xFF000000u : 0u;
        }
    }
}
