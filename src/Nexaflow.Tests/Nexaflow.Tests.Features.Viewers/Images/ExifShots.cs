using System.Globalization;
using System.IO;
using System.Text;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// Little-endian EXIF blocks saying when and where a shot was taken, and nothing else: the first directory pointing to the EXIF
/// directory, holding DateTimeOriginal, and to the GPS directory, holding the position — as a camera writes them.
/// </summary>
internal static class ExifShots
{
    private const ushort Ascii = 2, Long = 4, Rational = 5;

    public static byte[] Block(DateTime? taken = null, double? latitude = null, double? longitude = null)
    {
        var root = new List<Field>();
        var shot = new List<Field>();
        var gps = new List<Field>();
        if (taken is { } when)
            shot.Add(new Field(0x9003, Ascii, 20, Encoding.ASCII.GetBytes(when.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture) + "\0")));
        if (latitude is { } lat && longitude is { } lon)
        {
            gps.Add(new Field(0x0001, Ascii, 2, Encoding.ASCII.GetBytes(lat < 0 ? "S\0" : "N\0")));
            gps.Add(new Field(0x0002, Rational, 3, Degrees(Math.Abs(lat))));
            gps.Add(new Field(0x0003, Ascii, 2, Encoding.ASCII.GetBytes(lon < 0 ? "W\0" : "E\0")));
            gps.Add(new Field(0x0004, Rational, 3, Degrees(Math.Abs(lon))));
        }

        // Laid out as: header, the first directory, the EXIF directory, the GPS directory, then every value too long for its entry.
        static int Size(int entries) => 2 + 12 * entries + 4;
        int rootEntries = (shot.Count > 0 ? 1 : 0) + (gps.Count > 0 ? 1 : 0);
        int shotAt = 8 + Size(rootEntries);
        int gpsAt = shotAt + (shot.Count > 0 ? Size(shot.Count) : 0);
        int dataAt = gpsAt + (gps.Count > 0 ? Size(gps.Count) : 0);
        if (shot.Count > 0) root.Add(new Field(0x8769, Long, 1, BitConverter.GetBytes((uint)shotAt)));
        if (gps.Count > 0) root.Add(new Field(0x8825, Long, 1, BitConverter.GetBytes((uint)gpsAt)));

        var head = new byte[dataAt];
        var data = new MemoryStream();
        "II"u8.CopyTo(head);
        BitConverter.TryWriteBytes(head.AsSpan(2), (ushort)42);
        BitConverter.TryWriteBytes(head.AsSpan(4), 8u);
        Directory(head, 8, root, data, dataAt);
        if (shot.Count > 0) Directory(head, shotAt, shot, data, dataAt);
        if (gps.Count > 0) Directory(head, gpsAt, gps, data, dataAt);
        return [.. head, .. data.ToArray()];
    }

    private sealed record Field(ushort Tag, ushort Type, uint Count, byte[] Value);

    private static byte[] Degrees(double value)
    {
        double degrees = Math.Floor(value), minutes = Math.Floor((value - degrees) * 60), seconds = (value - degrees - minutes / 60) * 3600;
        var bytes = new byte[24];
        Write(bytes, 0, (uint)degrees, 1);
        Write(bytes, 8, (uint)minutes, 1);
        Write(bytes, 16, (uint)Math.Round(seconds * 1000), 1000);
        return bytes;

        static void Write(byte[] into, int at, uint numerator, uint denominator)
        {
            BitConverter.TryWriteBytes(into.AsSpan(at), numerator);
            BitConverter.TryWriteBytes(into.AsSpan(at + 4), denominator);
        }
    }

    private static void Directory(byte[] head, int at, List<Field> fields, MemoryStream data, int dataAt)
    {
        BitConverter.TryWriteBytes(head.AsSpan(at), (ushort)fields.Count);
        int entry = at + 2;
        foreach (var field in fields.OrderBy(f => f.Tag))
        {
            BitConverter.TryWriteBytes(head.AsSpan(entry), field.Tag);
            BitConverter.TryWriteBytes(head.AsSpan(entry + 2), field.Type);
            BitConverter.TryWriteBytes(head.AsSpan(entry + 4), field.Count);
            if (field.Value.Length <= 4) field.Value.CopyTo(head, entry + 8);
            else
            {
                BitConverter.TryWriteBytes(head.AsSpan(entry + 8), (uint)(dataAt + data.Length));
                data.Write(field.Value);
                if (data.Length % 2 == 1) data.WriteByte(0);
            }
            entry += 12;
        }
        // the next directory's offset stays zero
    }
}
