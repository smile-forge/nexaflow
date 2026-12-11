
namespace Nexaflow.IO.Common.Imaging;

/// <summary>A picture's transparency: <see cref="Alpha"/> row by row, a byte a pixel, 255 opaque.</summary>
public sealed record AlphaPicture(int Width, int Height, byte[] Alpha);
