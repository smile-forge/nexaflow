using System.Buffers.Binary;
using System.IO;

namespace Nexaflow.Features.Compressed.Handlers;

/// <summary>
/// A Chrome extension (.crx) is a zip behind a header of its own: <c>Cr24</c>, the format version, then for version 3 the length of a
/// protocol-buffer header, for version 2 the lengths of a public key and a signature. Where the zip starts is all a reader of the
/// archive needs; the header's proofs are the browser's to check.
/// </summary>
internal static class ChromeExtensionHeader
{
    /// <summary>Where the zip starts in <paramref name="file"/>, read from its start; null where it is no Chrome extension.</summary>
    public static long? ZipOffset(Stream file)
    {
        if (!file.CanSeek || file.Length < 16) return null;
        file.Position = 0;
        var head = new byte[16];
        file.ReadExactly(head);
        file.Position = 0;
        if (!head.AsSpan(0, 4).SequenceEqual("Cr24"u8)) return null;

        var offset = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(4)) switch
        {
            3 => 12L + BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8)),
            2 => 16L + BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(8)) + BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(12)),
            _ => (long?)null,
        };
        return offset is { } at && at < file.Length ? at : null;
    }
}
