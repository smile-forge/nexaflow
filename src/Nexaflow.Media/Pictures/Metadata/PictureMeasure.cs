using System.Buffers.Binary;

namespace Nexaflow.Media.Pictures.Metadata;

/// <summary>How large a PNG, JPEG or WebP picture is, read from its header alone.</summary>
public static class PictureMeasure
{
    /// <summary>The picture's width and height in pixels; null for a file of another kind, or one too damaged to say.</summary>
    public static (int Width, int Height)? Of(ReadOnlySpan<byte> file)
    {
        if (file.StartsWith(PngMetadata.Signature))
            return file.Length >= 24 && file.Slice(12, 4).SequenceEqual("IHDR"u8)
                ? Sized((int)BinaryPrimitives.ReadUInt32BigEndian(file[16..]), (int)BinaryPrimitives.ReadUInt32BigEndian(file[20..]))
                : null;
        if (file is [0xFF, 0xD8, 0xFF, ..]) return Jpeg(file);
        if (file.Length >= 12 && file[..4].SequenceEqual("RIFF"u8) && file.Slice(8, 4).SequenceEqual("WEBP"u8)) return Webp(file);
        return null;
    }

    /// <summary>The size a JPEG's start-of-frame segment gives, whichever coding it is.</summary>
    private static (int, int)? Jpeg(ReadOnlySpan<byte> file)
    {
        int at = 2;
        while (at + 4 <= file.Length)
        {
            if (file[at] != 0xFF) return null;
            byte marker = file[at + 1];
            if (marker == 0xFF) { at++; continue; }
            if (marker is 0xD9 or 0xDA) return null;
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7)) { at += 2; continue; }
            int length = BinaryPrimitives.ReadUInt16BigEndian(file[(at + 2)..]);
            bool frame = marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC);
            if (frame && at + 9 <= file.Length)
                return Sized(BinaryPrimitives.ReadUInt16BigEndian(file[(at + 7)..]), BinaryPrimitives.ReadUInt16BigEndian(file[(at + 5)..]));
            at += 2 + length;
        }
        return null;
    }

    /// <summary>The canvas a WebP's VP8X chunk declares, or the size its one VP8 or VP8L bitstream has.</summary>
    private static (int, int)? Webp(ReadOnlySpan<byte> file)
    {
        if (file.Length < 30) return null;
        var data = file[20..];
        return file.Slice(12, 4) switch
        {
            var c when c.SequenceEqual("VP8X"u8) => Sized(1 + (data[4] | data[5] << 8 | data[6] << 16), 1 + (data[7] | data[8] << 8 | data[9] << 16)),
            var c when c.SequenceEqual("VP8 "u8) && data[3] == 0x9D && data[4] == 0x01 && data[5] == 0x2A
                => Sized(BinaryPrimitives.ReadUInt16LittleEndian(data[6..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(data[8..]) & 0x3FFF),
            var c when c.SequenceEqual("VP8L"u8) && data[0] == 0x2F
                => BinaryPrimitives.ReadUInt32LittleEndian(data[1..]) is var bits ? Sized((int)(bits & 0x3FFF) + 1, (int)((bits >> 14) & 0x3FFF) + 1) : null,
            _ => null,
        };
    }

    private static (int, int)? Sized(int width, int height) => width > 0 && height > 0 ? (width, height) : null;
}
