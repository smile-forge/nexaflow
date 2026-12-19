namespace Nexaflow.Media.Pictures.Metadata;

/// <summary>
/// The XMP packet a PNG, JPEG or WebP file carries, read, and written in place — the file's pixels and its other metadata
/// kept as they are. A file of any other kind carries none here.
/// </summary>
public static class PictureXmp
{
    private static readonly PngMetadata Png = new();
    private static readonly JpegMetadata Jpeg = new();
    private static readonly WebpMetadata Webp = new();

    /// <summary>The metadata of a file of <paramref name="file"/>'s kind, known by its first bytes; null for a kind it does not read.</summary>
    public static IPictureMetadata? FormatOf(ReadOnlySpan<byte> file) =>
        file.StartsWith(PngMetadata.Signature) ? Png
      : file.Length >= 3 && file[0] == 0xFF && file[1] == 0xD8 && file[2] == 0xFF ? Jpeg
      : file.Length >= 12 && file[..4].SequenceEqual("RIFF"u8) && file.Slice(8, 4).SequenceEqual("WEBP"u8) ? Webp
      : null;

    /// <summary>The XMP packet <paramref name="file"/> carries; null where it carries none, or is of a kind not read.</summary>
    public static byte[]? Read(byte[] file) => FormatOf(file)?.Read(file).Xmp;

    /// <summary>
    /// <paramref name="file"/> carrying the packet <paramref name="change"/> makes of the one it has (null for none); a file
    /// of a kind not written is given back as it is.
    /// </summary>
    public static byte[] Written(byte[] file, Func<byte[]?, byte[]> change)
    {
        if (FormatOf(file) is not { } format) return file;
        var blocks = format.Read(file);
        return format.Write(file, blocks with { Xmp = change(blocks.Xmp) });
    }

    /// <summary>The properties of <paramref name="ns"/> the XMP packet <paramref name="file"/> carries holds; empty where it holds none.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> Properties(byte[] file, string ns) => XmpProperties.Read(Read(file), ns);

    /// <summary>
    /// <paramref name="file"/> with <paramref name="ns"/>'s properties in its XMP packet replaced by <paramref name="properties"/>,
    /// every other namespace's kept; a file of a kind not written is given back as it is.
    /// </summary>
    public static byte[] WithProperties(byte[] file, string ns, string prefix, IEnumerable<KeyValuePair<string, IReadOnlyList<string>>> properties,
                                        IReadOnlySet<string> lists) =>
        Written(file, packet => XmpProperties.Written(packet, ns, prefix, properties, lists));
}
