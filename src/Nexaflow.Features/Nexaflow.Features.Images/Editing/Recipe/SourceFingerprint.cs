using System.IO;
using System.Security.Cryptography;
using Nexaflow.IO.Common;
using Nexaflow.Media.Pictures.Metadata;

namespace Nexaflow.Features.Images.Editing.Recipe;

/// <summary>
/// The photo an edit was made for, as it was then: its length and time, a hash of its file sampled at both ends, and — what it
/// is known by — a hash of its picture alone (<see cref="PictureDataHash"/>), so a rating, a title or a tag written into its
/// metadata, by Nexaflow or by any other tool, leaves it the same photo. A fingerprint taken before that hash was kept has
/// none, and is matched by its file as it was until it is taken again.
/// </summary>
[LocalDiskOnly("fingerprints a photo that is a file on this disk, the only kind a recipe sidecar or a kept file is known by content for")]
public sealed record SourceFingerprint(long Length, DateTime LastWriteUtc, string ContentHash, string? PictureHash = null)
{
    private const int SampleBytes = 64 * 1024;

    public static SourceFingerprint Of(string path)
    {
        var info = new FileInfo(path);
        using var stream = Open(path);
        return new SourceFingerprint(info.Length, info.LastWriteTimeUtc, HashOf(stream, info.Length), PictureDataHash.Of(stream));
    }

    /// <summary>True when <paramref name="path"/> still holds the picture this fingerprint was taken from, whatever its metadata says now.</summary>
    public bool Matches(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return false;
        if (info.Length == Length && info.LastWriteTimeUtc == LastWriteUtc) return true;

        using var stream = Open(path);
        if (PictureHash is not null) return string.Equals(PictureDataHash.Of(stream), PictureHash, StringComparison.Ordinal);
        return info.Length == Length && string.Equals(HashOf(stream, info.Length), ContentHash, StringComparison.Ordinal);
    }

    private static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.RandomAccess);

    private static string HashOf(Stream stream, long length)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[SampleBytes];

        AppendRange(stream, sha, buffer, 0);
        if (length > SampleBytes) AppendRange(stream, sha, buffer, Math.Max(SampleBytes, length - SampleBytes));

        return Convert.ToHexString(sha.GetHashAndReset());
    }

    private static void AppendRange(Stream stream, IncrementalHash sha, byte[] buffer, long offset)
    {
        stream.Position = offset;
        int read = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        sha.AppendData(buffer, 0, read);
    }
}
