using System.IO;
using System.Runtime.InteropServices;

using Nexaflow.Media.Pictures;
using Nexaflow.Media.Png;

namespace Nexaflow.Features.Images.Editing.Codecs;

/// <summary>
/// PNGs of 16 bits a channel, read exactly through Windows Imaging Component (<see cref="WindowsPictures"/>) and written by
/// <see cref="PngEncoder"/>: Skia writes a 16-bit colour PNG but reads one back only as half floats, which hold fewer values, and
/// writes no 16-bit grey at all.
/// </summary>
public static class DeepPng
{
    private static ReadOnlySpan<byte> Signature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>What a PNG's header says of its pixels — bits a channel, and whether they are grey (with or without alpha) — or
    /// null where it is no PNG.</summary>
    public static (int Bits, bool Grey)? HeaderOf(ReadOnlySpan<byte> png)
    {
        if (png.Length < 26 || !png[..8].SequenceEqual(Signature)) return null;
        return (png[24], png[25] is 0 or 4);
    }

    /// <summary>Whether <paramref name="png"/> holds more than 8 bits a channel.</summary>
    public static bool IsDeep(ReadOnlySpan<byte> png) => HeaderOf(png) is { Bits: 16 };

    /// <summary>A PNG's pixels as 16-bit red, green, blue and alpha, not premultiplied — grey spread to all three, an 8-bit
    /// PNG's values widened exactly — and its size.</summary>
    /// <exception cref="InvalidDataException">It is not a PNG Windows reads.</exception>
    public static (ushort[] Rgba, int Width, int Height) Read(byte[] png)
    {
        var frame = WindowsPictures.DeepFrame(png) ?? throw new InvalidDataException("A layer's pixels are not a picture.");
        var rgba = new ushort[frame.Width * frame.Height * 4];
        Buffer.BlockCopy(frame.Pixels, 0, rgba, 0, frame.Pixels.Length);
        return (rgba, frame.Width, frame.Height);
    }

    /// <summary>
    /// 16-bit pixels as a 16-bit PNG: <paramref name="rgba"/> — red, green, blue and alpha, not premultiplied — as colour; or,
    /// <paramref name="grey"/> and wholly opaque, as 16-bit grey, which holds them in a quarter of the bytes.
    /// </summary>
    public static byte[] Write(ReadOnlySpan<ushort> rgba, int width, int height, bool grey)
    {
        if (!grey || !Opaque(rgba)) return PngEncoder.EncodeRgba16(rgba, width, height);
        var greys = new ushort[width * height];
        for (int i = 0; i < greys.Length; i++) greys[i] = rgba[i * 4];
        return PngEncoder.EncodeGrey16(greys, width, height);
    }

    private static bool Opaque(ReadOnlySpan<ushort> rgba)
    {
        for (int i = 3; i < rgba.Length; i += 4)
            if (rgba[i] != ushort.MaxValue) return false;
        return true;
    }

    /// <summary>16-bit pixels laid out as their bytes, as a tile of 16-bit colour holds them.</summary>
    public static ReadOnlySpan<byte> AsBytes(ushort[] samples) => MemoryMarshal.AsBytes(samples.AsSpan());
}
