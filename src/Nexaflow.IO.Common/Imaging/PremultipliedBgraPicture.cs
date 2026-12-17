namespace Nexaflow.IO.Common.Imaging;

/// <summary>A picture's pixels top-down as premultiplied blue, green, red and alpha, four bytes each with no padding — what a drawing surface takes as it is.</summary>
public sealed record PremultipliedBgraPicture(int Width, int Height, byte[] Bgra);
