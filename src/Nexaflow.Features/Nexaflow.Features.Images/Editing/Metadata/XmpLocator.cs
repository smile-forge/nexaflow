using System.Buffers.Binary;
using System.Text;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Media.Pictures.Metadata;

namespace Nexaflow.Features.Images.Editing.Metadata;

/// <summary>
/// A picture's XMP packet, found by walking its file's structure and seeking past everything else — a JPEG's segments up to its
/// image data, a PNG's chunks with each one's data skipped, a WebP's chunks, a TIFF's first directory — so reading the rating of
/// every picture in a folder reads a few kilobytes of each, not the pictures. Null where the file holds none, or is no container
/// that has a place for one.
/// </summary>
public static class XmpLocator
{
    /// <summary>The longest packet read: far beyond any rating's, short of a stray length sending a read through the whole file.</summary>
    private const int MaxPacket = 4 << 20;

    private static ReadOnlySpan<byte> JpegXmpHeader => "http://ns.adobe.com/xap/1.0/\0"u8;
    private const string PngXmpKeyword = "XML:com.adobe.xmp";
    private const ushort TiffXmpTag = 700;

    public static byte[]? Find(Stream file)
    {
        Span<byte> header = stackalloc byte[ImageContainers.HeaderLength];
        int read = file.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        file.Position = 0;
        try
        {
            return ImageContainers.Sniff(header[..read]) switch
            {
                ImageContainer.Jpeg => Jpeg(file),
                ImageContainer.Png  => Png(file),
                ImageContainer.Webp => Webp(file),
                ImageContainer.Tiff => Tiff(file),
                _                   => null,
            };
        }
        catch (EndOfStreamException)
        {
            return null;   // a file cut short holds no packet worth trusting
        }
    }

    private static byte[]? Jpeg(Stream file)
    {
        file.Position = 2;
        Span<byte> marker = stackalloc byte[4];
        while (true)
        {
            file.ReadExactly(marker);
            if (marker[0] != 0xFF) return null;
            byte kind = marker[1];
            if (kind is 0xDA or 0xD9) return null;   // the image data begins: metadata comes before it
            int length = BinaryPrimitives.ReadUInt16BigEndian(marker[2..]) - 2;
            if (length < 0) return null;
            long next = file.Position + length;
            if (kind == 0xE1 && length > JpegXmpHeader.Length)
            {
                var head = new byte[JpegXmpHeader.Length];
                file.ReadExactly(head);
                if (head.AsSpan().SequenceEqual(JpegXmpHeader))
                {
                    var packet = new byte[length - head.Length];
                    file.ReadExactly(packet);
                    return packet;
                }
            }
            file.Position = next;
        }
    }

    private static byte[]? Png(Stream file)
    {
        file.Position = 8;
        Span<byte> chunk = stackalloc byte[8];
        while (true)
        {
            file.ReadExactly(chunk);
            int length = BinaryPrimitives.ReadInt32BigEndian(chunk);
            if (length < 0) return null;
            var type = Encoding.ASCII.GetString(chunk[4..]);
            if (type == "IEND") return null;
            if (type == "iTXt" && length <= MaxPacket)
            {
                var data = new byte[length];
                file.ReadExactly(data);
                file.Position += 4;   // its CRC
                if (PngMetadata.Keyword(data) == PngXmpKeyword) return PngMetadata.ReadInternationalText(data);
                continue;
            }
            file.Position += length + 4L;   // its data and CRC, unread
        }
    }

    private static byte[]? Webp(Stream file)
    {
        file.Position = 12;
        Span<byte> chunk = stackalloc byte[8];
        while (file.Position + 8 <= file.Length)
        {
            file.ReadExactly(chunk);
            var fourCc = Encoding.ASCII.GetString(chunk[..4]);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if (fourCc == "XMP " && length <= MaxPacket)
            {
                var packet = new byte[length];
                file.ReadExactly(packet);
                return packet;
            }
            file.Position += length + (length & 1);   // chunks are padded to an even length
        }
        return null;
    }

    private static byte[]? Tiff(Stream file)
    {
        if (TiffXmp.Entry(file) is not { } entry || entry.Count > MaxPacket) return null;
        file.Position = entry.Offset;
        var packet = new byte[entry.Count];
        file.ReadExactly(packet);
        return packet;
    }
}
