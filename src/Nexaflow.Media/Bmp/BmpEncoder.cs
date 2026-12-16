using System.Buffers.Binary;

namespace Nexaflow.Media.Bmp;

/// <summary>
/// Writes a picture as a Windows bitmap with no imaging library: 32 bits a pixel — blue, green, red and the alpha in a fourth byte, which
/// readers of a plain bitmap take as unused — its rows from the bottom up, at 96 pixels an inch, as a BITMAPINFOHEADER describes them.
/// </summary>
public static class BmpEncoder
{
    private const int FileHeader = 14, InfoHeader = 40;

    /// <summary>A metre's worth of pixels at 96 to the inch.</summary>
    private const int PixelsPerMetre = 3780;

    /// <summary>The picture <paramref name="bgra"/> holds, row by row from the top, four bytes a pixel: blue, green, red and alpha.</summary>
    public static byte[] EncodeBgra(ReadOnlySpan<byte> bgra, int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var stride = checked(width * 4);
        if (bgra.Length != checked(stride * height))
            throw new ArgumentException($"{width}x{height} BGRA takes {stride * height} bytes, not {bgra.Length}.", nameof(bgra));

        var pixels = stride * height;
        var bmp = new byte[checked(FileHeader + InfoHeader + pixels)];
        var at = bmp.AsSpan();
        "BM"u8.CopyTo(at);
        BinaryPrimitives.WriteInt32LittleEndian(at[2..], bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(at[10..], FileHeader + InfoHeader);

        var info = at[FileHeader..];
        BinaryPrimitives.WriteInt32LittleEndian(info, InfoHeader);
        BinaryPrimitives.WriteInt32LittleEndian(info[4..], width);
        BinaryPrimitives.WriteInt32LittleEndian(info[8..], height);            // positive: the rows run from the bottom up
        BinaryPrimitives.WriteInt16LittleEndian(info[12..], 1);                // one plane
        BinaryPrimitives.WriteInt16LittleEndian(info[14..], 32);               // bits a pixel, uncompressed (BI_RGB, 0)
        BinaryPrimitives.WriteInt32LittleEndian(info[20..], pixels);
        BinaryPrimitives.WriteInt32LittleEndian(info[24..], PixelsPerMetre);
        BinaryPrimitives.WriteInt32LittleEndian(info[28..], PixelsPerMetre);

        var rows = at[(FileHeader + InfoHeader)..];
        for (var y = 0; y < height; y++)
            bgra.Slice((height - 1 - y) * stride, stride).CopyTo(rows[(y * stride)..]);
        return bmp;
    }
}
