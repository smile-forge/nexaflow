using SkiaSharp;

namespace Nexaflow.Features.Scratchpad.Models;

/// <summary>
/// How big a note holding a picture starts: big enough to show the picture whole, no bigger than a picture should take of a board, and
/// never smaller than a note that can still be held and read. The picture keeps its shape; its size is read from its header, not decoded.
/// </summary>
public static class PictureFootprint
{
    /// <summary>The longest side a picture is shown at, and the smallest side a note is given.</summary>
    private const double Largest = 360, Smallest = 140;

    /// <summary>What a note adds round its picture: the editor's margins across, and its header, margins and grip down.</summary>
    private const double Across = 16, Down = 44;

    /// <summary>The note's size for a picture of <paramref name="width"/>×<paramref name="height"/> pixels.</summary>
    public static (double Width, double Height) For(double width, double height)
    {
        var scale = Math.Min(1.0, Largest / Math.Max(width, height));
        return (Math.Max(Smallest, width * scale + Across), Math.Max(Smallest, height * scale + Down));
    }

    /// <summary>Sizes <paramref name="note"/> for the picture at <paramref name="path"/>; one whose size cannot be read leaves it as it is.</summary>
    public static void Fit(PostItNote note, string path)
    {
        if (PixelSize(path) is not { } size) return;
        (note.Width, note.Height) = For(size.Width, size.Height);
    }

    /// <summary>The picture's size in pixels, from its header, or null where it is no picture that can be read.</summary>
    public static (int Width, int Height)? PixelSize(string path)
    {
        try
        {
            using var codec = SKCodec.Create(path);
            return codec?.Info is { Width: > 0, Height: > 0 } info ? (info.Width, info.Height) : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { return null; }
    }
}
