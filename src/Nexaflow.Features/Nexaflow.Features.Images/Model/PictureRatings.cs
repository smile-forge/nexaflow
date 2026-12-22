using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Codecs;
using Nexaflow.Features.Images.Editing.Metadata;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Images.Model;

/// <summary>Why a picture cannot be rated; <see cref="None"/> where it can.</summary>
public enum RatingRefusal
{
    None,

    /// <summary>Its format has no place for a rating: a GIF, a BMP, an icon.</summary>
    Format,

    /// <summary>It is inside an archive, or on a location such as a WSL distro, where its file cannot be rewritten in place.</summary>
    NotOnThisDisk,

    /// <summary>Its file is read-only.</summary>
    ReadOnly,
}

/// <summary>
/// The ratings kept in pictures' own files (<see cref="PictureRating"/>): which pictures can hold one, what each says, and writing
/// a new one in. Only the file's metadata changes — never its pixels — and its date modified is kept, so culling a folder leaves
/// it sorted as it was. Reading seeks to the metadata rather than reading the picture, so a whole folder's ratings come quickly.
/// </summary>
public sealed class PictureRatings(IVirtualFileSystem files, MetadataTransfer metadata)
{
    /// <summary>How often, and how long apart, a write waits for a moment when nothing else holds the file open.</summary>
    private const int ReplaceTries = 6;
    private static readonly TimeSpan ReplacePause = TimeSpan.FromMilliseconds(60);

    public RatingRefusal WhyNotRateable(string path)
    {
        if (ImageContainers.FromExtension(path) is not (ImageContainer.Jpeg or ImageContainer.Png or ImageContainer.Webp or ImageContainer.Tiff))
            return RatingRefusal.Format;
        if (files.IsOnLocation(path) || !IsInAFolderHere(path)) return RatingRefusal.NotOnThisDisk;
        return IsReadOnly(path) ? RatingRefusal.ReadOnly : RatingRefusal.None;
    }

    /// <summary>The rating <paramref name="path"/>'s file holds; unrated where it holds none, or cannot hold or be read for one.</summary>
    [LocalDiskOnly("a rating is read by seeking through the picture's own file on this disk")]
    public PictureRating Read(string path)
    {
        if (WhyNotRateable(path) is RatingRefusal.Format or RatingRefusal.NotOnThisDisk) return PictureRating.None;
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);
            return XmpLocator.Find(file) is { } packet ? XmpRating.Read(packet) : PictureRating.None;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return PictureRating.None;
        }
    }

    /// <summary>
    /// <paramref name="rating"/> written into <paramref name="path"/>'s file: written beside it in full and then put in its place,
    /// so nothing ever reads it half written, and its date modified set back to what it was.
    /// </summary>
    /// <exception cref="IOException">The file could not be read, rewritten or replaced — it is as it was.</exception>
    [LocalDiskOnly("the rating is written into the picture's own file on this disk, and the file replaced in place")]
    public async Task WriteAsync(string path, PictureRating rating, CancellationToken ct = default)
    {
        if (WhyNotRateable(path) != RatingRefusal.None) throw new IOException($"{path} cannot hold a rating.");

        var modified = File.GetLastWriteTimeUtc(path);
        var file = await File.ReadAllBytesAsync(path, ct);
        var rated = Rated(file, rating) ?? throw new IOException($"{path} has no place for a rating.");

        var beside = Path.Combine(Path.GetDirectoryName(path)!, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.rating");
        try
        {
            await File.WriteAllBytesAsync(beside, rated, ct);
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    File.Replace(beside, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
                    break;
                }
                catch (IOException) when (attempt < ReplaceTries)
                {
                    await Task.Delay(ReplacePause, ct);   // a decode still reading it lets go in a moment
                }
            }
            File.SetLastWriteTimeUtc(path, modified);
        }
        finally
        {
            if (File.Exists(beside)) File.Delete(beside);
        }
    }

    /// <summary><paramref name="file"/> saying <paramref name="rating"/>, everything but its metadata as it was; null where its format has no place for one.</summary>
    internal byte[]? Rated(byte[] file, PictureRating rating)
    {
        var container = ImageContainers.Sniff(file.AsSpan(0, Math.Min(file.Length, ImageContainers.HeaderLength)));
        if (container == ImageContainer.Tiff)
        {
            var packet = XmpRating.With(metadata.Read(file, container).Xmp, rating);
            return TiffXmp.WithPacket(ExifBlock.Rated(file, rating), packet);
        }
        if (!metadata.CanWrite(container)) return null;

        var blocks = metadata.Read(file, container);
        return metadata.Write(file, container, blocks with
        {
            Xmp  = XmpRating.With(blocks.Xmp, rating),
            Exif = blocks.Exif is { } exif ? ExifBlock.Rated(exif, rating) : null,
        });
    }

    /// <summary>Whether the picture is a file in a folder on this disk — not one in an archive. Its folder is asked for, since the picture
    /// itself is not there for a moment as a rating's file is put in its place.</summary>
    [LocalDiskOnly("whether the picture's folder is one on this disk")]
    private static bool IsInAFolderHere(string path) => Path.GetDirectoryName(path) is { Length: > 0 } folder && Directory.Exists(folder);

    /// <summary>Whether the file refuses a write. One not there is not read-only — for a moment, as a rating's file is put in its place, the
    /// picture's is not — though its attributes, which are none, read as if it were.</summary>
    [LocalDiskOnly("whether the picture's own file on this disk can be written")]
    private static bool IsReadOnly(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return file.Exists && file.IsReadOnly;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException) { return true; }
    }
}
