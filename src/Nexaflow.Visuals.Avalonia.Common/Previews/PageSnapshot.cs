using System.Buffers.Binary;
using Avalonia.Media.Imaging;

namespace Nexaflow.Visuals.Avalonia.Common.Previews;

/// <summary>
/// A page's picture of itself for the conversation's context preview, where its live view (a browser, a 3D
/// viewport) cannot be shown a second time. Decodes a PNG the page captured no larger than
/// <see cref="MaxEdge"/>, so the full-size capture is not kept; the bitmap is immutable, so the preview can show it from
/// wherever it is built.
/// </summary>
public static class PageSnapshot
{
    /// <summary>The longest edge a snapshot keeps: enough to recognise the page in the narrow context panel.</summary>
    public const int MaxEdge = 480;

    // The PNG signature, then the IHDR chunk: its length and type, then the width and height, big-endian.
    private const int SignatureBytes = 8, WidthAt = 16, HeightAt = 20, HeaderEnd = 24;

    public static Bitmap Decode(byte[] png)
    {
        var (width, height) = SizeOf(png);
        using var stream = new MemoryStream(png, writable: false);

        if (width >= height && width > MaxEdge) return Bitmap.DecodeToWidth(stream, MaxEdge, BitmapInterpolationMode.HighQuality);
        if (height > width && height > MaxEdge) return Bitmap.DecodeToHeight(stream, MaxEdge, BitmapInterpolationMode.HighQuality);
        return new Bitmap(stream);
    }

    /// <summary>The picture's size, read from its header alone, so a small capture is decoded once, as it is.</summary>
    private static (int Width, int Height) SizeOf(byte[] png)
    {
        if (png.Length < HeaderEnd || !png.AsSpan(0, SignatureBytes).SequenceEqual(Signature) || !png.AsSpan(12, 4).SequenceEqual("IHDR"u8))
            throw new ArgumentException("A page snapshot is a PNG; this is not one.", nameof(png));

        return ((int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(WidthAt)), (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(HeightAt)));
    }

    private static ReadOnlySpan<byte> Signature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
}
