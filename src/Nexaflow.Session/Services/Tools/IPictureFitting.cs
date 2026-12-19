using Nexaflow.Providers.Common;

namespace Nexaflow.Session.Services.Tools;

/// <summary>
/// Fits a picture to the exact frame a video model starts its clip from — cut to the frame's proportions about its centre, then
/// scaled — or shrinks it to a thumbnail, which the UI toolkit's imaging does, so the app supplies it.
/// </summary>
public interface IPictureFitting
{
    /// <summary><paramref name="picture"/> cut to the frame's proportions about its centre, then scaled to <paramref name="width"/>
    /// × <paramref name="height"/>, as a PNG.</summary>
    MediaBytes FitToFrame(MediaBytes picture, int width, int height);

    /// <summary><paramref name="picture"/> scaled down whole, its longest side <paramref name="longEdge"/> pixels at most, as a WebP:
    /// a thumbnail.</summary>
    /// <exception cref="System.IO.InvalidDataException">The picture could not be read.</exception>
    MediaBytes ShrunkToWebp(MediaBytes picture, int longEdge);

    /// <summary>A picture of any kind this machine reads — BMP, GIF, TIFF, HEIF and the rest — encoded again as a PNG, for a model that
    /// takes PNG, JPEG or WebP alone; null where <paramref name="file"/> is no picture it reads.</summary>
    MediaBytes? AsPng(byte[] file);
}

