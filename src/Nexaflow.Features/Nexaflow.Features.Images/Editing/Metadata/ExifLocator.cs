using System.Buffers.Binary;
using System.Text;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Media.Pictures.Metadata;

namespace Nexaflow.Features.Images.Editing.Metadata;

/// <summary>
/// A picture's EXIF block — the TIFF-shaped directories a camera writes, as <see cref="MetadataBlocks.Exif"/> holds them — found by
/// walking its file's structure and seeking past everything else, as <see cref="XmpLocator"/> finds its XMP: a JPEG's APP1 segment
/// before its image data, a PNG's eXIf chunk, a WebP's EXIF chunk. So when and where every picture in a folder was taken is read
/// from a few kilobytes of each. A TIFF is its own EXIF block, its tags pointing anywhere in it, so it is read whole. Null where the
/// file holds none, or is no container that has a place for one.
/// </summary>
public static class ExifLocator
{
    /// <summary>The longest block read: far beyond any camera's, short of a stray length sending a read through the whole file.</summary>
    private const int MaxBlock = 4 << 20;

    /// <summary>The longest TIFF read whole for its tags.</summary>
    private const long MaxTiff = 256L << 20;

    private static ReadOnlySpan<byte> ExifHeader => "Exif\0\0"u8;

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
            return null;   // a file cut short holds no block worth trusting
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
            if (kind == 0xE1 && length > ExifHeader.Length)
            {
                var head = new byte[ExifHeader.Length];
                file.ReadExactly(head);
                if (head.AsSpan().SequenceEqual(ExifHeader))
                {
                    var block = new byte[length - head.Length];
                    file.ReadExactly(block);
                    return block;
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
            if (type == "eXIf" && length <= MaxBlock)
            {
                var block = new byte[length];
                file.ReadExactly(block);
                return WithoutHeader(block);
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
            if (fourCc == "EXIF" && length <= MaxBlock)
            {
                var block = new byte[length];
                file.ReadExactly(block);
                return WithoutHeader(block);
            }
            file.Position += length + (length & 1);   // chunks are padded to an even length
        }
        return null;
    }

    private static byte[]? Tiff(Stream file)
    {
        if (file.Length > MaxTiff) return null;
        var whole = new byte[file.Length];
        file.ReadExactly(whole);
        return whole;
    }

    /// <summary>Some writers put a JPEG's "Exif" header before a PNG's or a WebP's block too; the block is what follows it.</summary>
    private static byte[] WithoutHeader(byte[] block) => block.AsSpan().StartsWith(ExifHeader) ? block[ExifHeader.Length..] : block;
}
