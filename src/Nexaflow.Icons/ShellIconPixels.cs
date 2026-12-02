namespace Nexaflow.Icons;

/// <summary>
/// An icon the shell drew: 32-bit premultiplied BGRA pixels, top row first, <see cref="Width"/> × <see cref="Height"/>. It names
/// no UI toolkit, so any toolkit makes its own picture of it. The caches hand out one instance per icon drawn, so a toolkit
/// can convert each once and keep its picture beside it.
/// </summary>
public sealed class ShellIconPixels(int width, int height, byte[] pixels)
{
    public int Width { get; } = width;

    public int Height { get; } = height;

    /// <summary>The pixels, <see cref="Stride"/> bytes to a row.</summary>
    public byte[] Pixels { get; } = pixels;

    /// <summary>The bytes in one row.</summary>
    public int Stride => Width * 4;
}
