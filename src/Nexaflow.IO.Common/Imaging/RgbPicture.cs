
namespace Nexaflow.IO.Common.Imaging;

/// <summary>A picture as 8-bit RGB: <see cref="Rgb"/> row by row, three bytes a pixel.</summary>
public sealed record RgbPicture(int Width, int Height, byte[] Rgb);
