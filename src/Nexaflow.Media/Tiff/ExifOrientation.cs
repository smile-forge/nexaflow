using System.Buffers.Binary;

namespace Nexaflow.Media.Tiff;

/// <summary>
/// Which way up a photograph is meant to be seen, as the EXIF its camera wrote says: the TIFF directory inside a JPEG's APP1 segment.
/// </summary>
public static class ExifOrientation
{
    /// <summary>
    /// The EXIF orientation <paramref name="jpeg"/> states, 1 to 8 — 2 mirrored across, 3 turned half round, 4 mirrored top to bottom, 5
    /// mirrored across and turned three quarters clockwise, 6 turned a quarter clockwise, 7 mirrored across and turned a quarter clockwise,
    /// 8 turned three quarters clockwise — or 1 where it states none, or its EXIF cannot be read.
    /// </summary>
    public static int OfJpeg(ReadOnlyMemory<byte> jpeg)
    {
        var bytes = jpeg.Span;
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return 1;
        var at = 2;
        while (at + 4 <= bytes.Length && bytes[at] == 0xFF)
        {
            var marker = bytes[at + 1];
            if (marker == 0xFF) { at++; continue; }        // a fill byte before a marker
            if (marker is 0xDA or 0xD9) return 1;            // the first scan, or the end: no EXIF came before it
            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes[(at + 2)..]);
            if (length < 2 || at + 2 + length > bytes.Length) return 1;
            var body = jpeg.Slice(at + 4, length - 2);
            if (marker == 0xE1 && body.Span.StartsWith("Exif\0\0"u8))
            {
                try
                {
                    return TiffDirectory.Read(body[6..])?.Orientation ?? 1;
                }
                catch (InvalidDataException)
                {
                    return 1;
                }
            }
            at += 2 + length;
        }
        return 1;
    }
}
