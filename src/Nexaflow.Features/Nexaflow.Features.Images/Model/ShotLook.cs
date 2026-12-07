using System.Numerics;
using Nexaflow.Features.Images.Details;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using SkiaSharp;

namespace Nexaflow.Features.Images.Model;

/// <summary>
/// What a burst is judged by in one shot: when it was taken, its size, a fingerprint of how it looks — near alike for shots of
/// one scene — and how sharp it is.
/// </summary>
/// <param name="Taken">When the camera took it, to the second.</param>
/// <param name="Look">A 64-bit difference hash of it in grey: neighbouring shots of one scene differ in only a few bits.</param>
/// <param name="Sharpness">The variance of its Laplacian — the measure of focus and of shake: the higher, the crisper its edges.</param>
public sealed record ShotLook(DateTime Taken, int Width, int Height, ulong Look, double Sharpness)
{
    /// <summary>The longest edge a shot is judged at: enough for focus to show, little enough to judge a folder quickly.</summary>
    public const int JudgedEdge = 1024;

    /// <summary>How many of the 64 bits two shots of one scene may differ in.</summary>
    public const int AlikeBits = 12;

    public bool LooksLike(ShotLook other) => BitOperations.PopCount(Look ^ other.Look) <= AlikeBits;

    /// <summary>When <paramref name="path"/> was taken, as its camera wrote it; null where it does not say or cannot be read.</summary>
    public static async Task<DateTime?> TakenAsync(ImageEditingServices editing, string path, CancellationToken ct)
    {
        try
        {
            var file = await editing.ReadSourceAsync(path, ct).ConfigureAwait(false);
            return ExifFacts.Read(editing.Metadata.Read(file, ImageContainers.Sniff(file)).Exif).Taken;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary><paramref name="path"/>'s look, taken at <paramref name="taken"/>, from a decode at <see cref="JudgedEdge"/>; null where it cannot be decoded.</summary>
    public static async Task<ShotLook?> ReadAsync(ImageEditingServices editing, string path, DateTime taken, CancellationToken ct)
    {
        try
        {
            using var decoded = await editing.DecodeAsync(path, JudgedEdge, ct).ConfigureAwait(false);
            var size = decoded.StoredFullSize;
            var grey = Grey(decoded.Pixels, out int width, out int height);
            return new ShotLook(taken, size.Width, size.Height, DifferenceHash(grey, width, height), LaplacianVariance(grey, width, height));
        }
        catch (Exception failure) when (failure is ImageDecodeException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }

    private static byte[] Grey(SKImage picture, out int width, out int height)
    {
        width = picture.Width;
        height = picture.Height;
        var info = new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque);
        var grey = new byte[width * height];
        unsafe
        {
            fixed (byte* at = grey)
                if (!picture.ReadPixels(info, (IntPtr)at, width, 0, 0)) throw new ImageDecodeException("The shot could not be read in grey.");
        }
        return grey;
    }

    /// <summary>The variance of the 4-neighbour Laplacian over the picture: flat or blurred pictures score low, crisp ones high.</summary>
    internal static double LaplacianVariance(byte[] grey, int width, int height)
    {
        if (width < 3 || height < 3) return 0;
        double sum = 0, squares = 0;
        long count = 0;
        for (int y = 1; y < height - 1; y++)
        {
            int row = y * width;
            for (int x = 1; x < width - 1; x++)
            {
                int i = row + x;
                double edge = grey[i - width] + grey[i + width] + grey[i - 1] + grey[i + 1] - 4.0 * grey[i];
                sum += edge;
                squares += edge * edge;
                count++;
            }
        }
        double mean = sum / count;
        return squares / count - mean * mean;
    }

    /// <summary>
    /// The picture brought down to 9 × 8 cells of average grey, each bit saying whether a cell is brighter than the one to its
    /// right: alike pictures share most bits, whatever their exposure.
    /// </summary>
    internal static ulong DifferenceHash(byte[] grey, int width, int height)
    {
        Span<double> cells = stackalloc double[9 * 8];
        for (int cy = 0; cy < 8; cy++)
            for (int cx = 0; cx < 9; cx++)
            {
                int x0 = cx * width / 9, x1 = Math.Max(x0 + 1, (cx + 1) * width / 9);
                int y0 = cy * height / 8, y1 = Math.Max(y0 + 1, (cy + 1) * height / 8);
                double total = 0;
                for (int y = y0; y < y1; y++)
                    for (int x = x0; x < x1; x++) total += grey[y * width + x];
                cells[cy * 9 + cx] = total / ((x1 - x0) * (y1 - y0));
            }

        ulong hash = 0;
        for (int cy = 0; cy < 8; cy++)
            for (int cx = 0; cx < 8; cx++)
                if (cells[cy * 9 + cx] > cells[cy * 9 + cx + 1]) hash |= 1UL << (cy * 8 + cx);
        return hash;
    }
}
