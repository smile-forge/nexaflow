using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// What sampling a pixel off the screen asks of the operating system: a photograph of the whole desktop, the monitors it spans,
/// where the pointer is, and laying a window over one monitor to the pixel whatever its scale. The app hands its system's
/// means to <see cref="ScreenEyedropper.Use"/>; a system without one has no eyedropper.
/// </summary>
public interface IScreenSampling
{
    /// <summary>The whole virtual desktop as it looks now.</summary>
    ScreenPicture Photograph();

    /// <summary>Every monitor's bounds, in screen pixels.</summary>
    IReadOnlyList<PixelRect> Monitors();

    /// <summary>Where the pointer is now, in screen pixels.</summary>
    PixelPoint Pointer();

    /// <summary>Lays <paramref name="window"/> over <paramref name="bounds"/> to the pixel, above every other window, without taking the focus.</summary>
    void PlaceOver(Window window, PixelRect bounds);
}

/// <summary>The desktop photographed: its pixels top-down as BGRA, four bytes each with no padding, and where its top-left sits in screen pixels.</summary>
public sealed record ScreenPicture(byte[] Bgra, PixelSize Size, PixelPoint Origin);
