using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace Nexaflow.Media.Pictures;

/// <summary>A picture as eight-bit blue, green, red and alpha, the alpha not multiplied in: <see cref="Bgra"/> row by row, four bytes a pixel.</summary>
public sealed record BgraPicture(int Width, int Height, byte[] Bgra)
{
    /// <summary>
    /// The picture as it is meant to be seen, where its EXIF <paramref name="orientation"/> says it is stored turned or mirrored: 2 mirrored
    /// across, 3 turned half round, 4 mirrored top to bottom, 5 mirrored across and turned three quarters clockwise, 6 turned a quarter
    /// clockwise, 7 mirrored across and turned a quarter clockwise, 8 turned three quarters clockwise. Itself for 1, or anything else.
    /// </summary>
    public BgraPicture Upright(int orientation)
    {
        var (mirrored, quarters) = orientation switch
        {
            2 => (true, 0),
            3 => (false, 2),
            4 => (true, 2),
            5 => (true, 3),
            6 => (false, 1),
            7 => (true, 1),
            8 => (false, 3),
            _ => (false, 0),
        };

        var picture = mirrored ? Mirrored() : this;
        return quarters == 0 ? picture : picture.Turned(quarters);
    }

    /// <summary>Mirrored left to right.</summary>
    private BgraPicture Mirrored()
    {
        var to = new byte[Bgra.Length];
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
            Array.Copy(Bgra, ((y * Width) + x) * 4, to, ((y * Width) + (Width - 1 - x)) * 4, 4);
        return new BgraPicture(Width, Height, to);
    }

    /// <summary>Turned <paramref name="quarters"/> quarters clockwise, 1 to 3.</summary>
    private BgraPicture Turned(int quarters)
    {
        var (width, height) = quarters == 2 ? (Width, Height) : (Height, Width);
        var to = new byte[Bgra.Length];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var (fromX, fromY) = quarters switch
            {
                1 => (y, Height - 1 - x),
                2 => (Width - 1 - x, Height - 1 - y),
                _ => (Width - 1 - y, x),
            };
            Array.Copy(Bgra, ((fromY * Width) + fromX) * 4, to, ((y * width) + x) * 4, 4);
        }

        return new BgraPicture(width, height, to);
    }
}
