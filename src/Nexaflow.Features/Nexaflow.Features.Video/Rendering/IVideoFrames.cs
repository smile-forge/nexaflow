namespace Nexaflow.Features.Video.Rendering;

/// <summary>
/// The decoded picture of a playing video, as a surface reads it: the size frames come at, and the latest of them copied out on
/// request. Frames are 32-bit BGRA, opaque, rows top to bottom. Any number of surfaces may read the same frames — the tab and the
/// fullscreen window both do — each keeping its own count of the frame it last copied.
/// </summary>
public interface IVideoFrames
{
    /// <summary>The width frames are decoded at, in pixels; 0 until the first frame's format is known.</summary>
    int Width { get; }

    /// <summary>The height frames are decoded at, in pixels; 0 until the first frame's format is known.</summary>
    int Height { get; }

    /// <summary>Raised on the decoding thread each time a new frame is ready to be copied. A handler only notes it, and copies the
    /// frame on its own thread.</summary>
    event Action? FrameArrived;

    /// <summary>
    /// Copies the latest frame into <paramref name="destination"/> (<paramref name="width"/> × <paramref name="height"/> pixels,
    /// <paramref name="destinationStride"/> bytes a row) when it is newer than <paramref name="seen"/>, and moves
    /// <paramref name="seen"/> on to it. False, copying nothing, when there is no newer frame or frames now come at another size.
    /// </summary>
    bool CopyLatest(IntPtr destination, int destinationStride, int width, int height, ref long seen);
}
