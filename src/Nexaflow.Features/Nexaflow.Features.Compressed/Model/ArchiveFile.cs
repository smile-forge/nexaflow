using System.Text;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;

namespace Nexaflow.Features.Compressed.Model;

/// <summary>How a check of an archive went: the files that read back whole, and those that did not.</summary>
public readonly record struct ArchiveIntegrity(int Readable, int Failed)
{
    public int Total => Readable + Failed;
}

/// <summary>Why an entry's text was, or was not, read.</summary>
public enum ArchiveEntryReadKind
{
    /// <summary>Read: <see cref="ArchiveEntryRead.Text"/> holds it.</summary>
    Text,

    /// <summary>The archive is encrypted, so no entry reads without its password.</summary>
    Encrypted,

    /// <summary>No file entry has that path.</summary>
    Missing,

    /// <summary>Larger than a read takes.</summary>
    TooLarge,

    /// <summary>Its bytes are not text.</summary>
    Binary,
}

/// <summary>One entry's text, or why it was not read: <see cref="Path"/> is the entry's path inside the archive, and
/// <see cref="Size"/> its size — the archive's account of it, or the bytes read.</summary>
public sealed record ArchiveEntryRead(ArchiveEntryReadKind Kind, string Path, long Size, string? Text = null);

/// <summary>
/// The archive at a path, read and changed through the runtime's file system — on disk, inside another archive or on a location.
/// Everything the page does to an archive is here: read its contents, check it, extract it, add to it, rewrite it at another level
/// or in another format, and encrypt or decrypt a copy. A copy is written beside the archive under a name not already taken, and
/// nothing appears there unless it is written whole. Nothing here is the page's: no view, no shell, no thread.
/// </summary>
public sealed class ArchiveFile(string path, IVirtualFileSystem vfs)
{
    /// <summary>Multi-entry containers: always somewhere an archive can be converted to.</summary>
    private static readonly string[] ContainerFormats = ["zip", "tar", "tar.gz", "tar.bz2", "tar.zst", "tar.lz4", "tar.br"];

    /// <summary>Single-stream codecs: somewhere to convert only an archive of exactly one file, since a stream holds no folder.</summary>
    private static readonly string[] StreamFormats = ["gz", "bz2", "zst", "lz4", "br"];

    /// <summary>The archive's path, as the file system names it.</summary>
    public string Path { get; } = path;

    /// <summary>Its file name without the extension: what a derived copy is named after.</summary>
    public string Stem => System.IO.Path.GetFileNameWithoutExtension(Path);

    /// <summary>The path of the entry <paramref name="archivePath"/> inside it — what the file system opens it by.</summary>
    public string EntryPath(string archivePath) =>
        System.IO.Path.Combine(Path, archivePath.Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>What it holds, or null when no handler recognises it. A failure to read it is thrown, for the page to say why.</summary>
    public async Task<ArchiveContents?> ReadAsync() =>
        await vfs.DescribeArchiveAsync(Path) is { } summary ? ArchiveContents.Of(summary) : null;

    /// <summary>Reads every file of <paramref name="contents"/> back whole, to find damage before anything relies on it.</summary>
    public async Task<ArchiveIntegrity> CheckAsync(ArchiveContents contents)
    {
        int readable = 0, failed = 0;
        foreach (var entry in contents.Listing(null).Where(e => !e.IsDirectory))
        {
            try
            {
                await using var stream = await vfs.OpenReadAsync(EntryPath(entry.Name), ReadIntent.Sequential);
                await stream.CopyToAsync(Stream.Null);
                readable++;
            }
            catch { failed++; }
        }
        return new ArchiveIntegrity(readable, failed);
    }

    /// <summary>Writes every entry out under <paramref name="destination"/>, shaped as it is inside.</summary>
    public Task ExtractAllAsync(string destination) => vfs.ExtractAllAsync(Path, destination).AsTask();

    /// <summary>The files among <paramref name="sources"/>, each to go in at the top of the archive by its own name; a folder, or a
    /// path with nothing there, is left out.</summary>
    public async Task<IReadOnlyList<(string SourcePath, string EntryName)>> FilesToAddAsync(IReadOnlyList<string> sources)
    {
        var files = new List<(string SourcePath, string EntryName)>();
        foreach (var source in sources)
            if (await IsFileAsync(source)) files.Add((source, System.IO.Path.GetFileName(source)));
        return files;
    }

    /// <summary>Adds <paramref name="files"/> to the archive in place.</summary>
    public Task AddAsync(IReadOnlyList<(string SourcePath, string EntryName)> files) => vfs.AddFilesAsync(Path, files).AsTask();

    /// <summary>Whether it can be rewritten at another compression level: a format the file system writes, and one that compresses —
    /// a plain .tar does not.</summary>
    public bool CanRecompress =>
        vfs.CanCreate(System.IO.Path.GetFileName(Path))
        && !System.IO.Path.GetExtension(Path).Equals(".tar", StringComparison.OrdinalIgnoreCase);

    /// <summary>Rewrites it in place at <paramref name="level"/> (0 stores, 9 is smallest).</summary>
    public Task RecompressAsync(int level) =>
        vfs.RepackageAsync(Path, Path, new ArchiveWriteOptions { CompressionLevel = level }).AsTask();

    /// <summary>The formats it can be converted to — never its own, only those the file system writes, and a single-stream codec
    /// only for an archive of <paramref name="fileCount"/> one.</summary>
    public IReadOnlyList<string> ConvertTargets(int fileCount)
    {
        var name = System.IO.Path.GetFileName(Path).ToLowerInvariant();
        return ContainerFormats.Concat(fileCount == 1 ? StreamFormats : [])
            .Where(format => !name.EndsWith("." + format, StringComparison.Ordinal) && vfs.CanCreate("x." + format))
            .ToList();
    }

    /// <summary>Writes a copy in <paramref name="format"/> beside it, named <paramref name="stem"/>; returns where.</summary>
    public async Task<string> ConvertAsync(string format, string stem)
    {
        var destination = await FreeSiblingAsync(stem, "." + format);
        await vfs.RepackageAsync(Path, destination, null);
        return destination;
    }

    /// <summary>Writes an encrypted copy beside it, named <paramref name="stem"/>; returns where.</summary>
    public Task<string> EncryptAsync(IArchiveEncryptor encryptor, string password, string stem) =>
        TranscodeAsync(stem, (source, target) => encryptor.Encrypt(source, target, password));

    /// <summary>Writes a decrypted copy beside it, named <paramref name="stem"/>; returns where. A wrong password throws.</summary>
    public Task<string> DecryptAsync(IArchiveEncryptor encryptor, string password, string stem) =>
        TranscodeAsync(stem, (source, target) => encryptor.Decrypt(source, target, password));

    /// <summary>
    /// The text of the file entry at <paramref name="archivePath"/> in <paramref name="contents"/>, read without extracting it — unless
    /// the archive is encrypted, there is no such file, it is larger than <paramref name="maxBytes"/>, or its bytes are not text.
    /// A failure to read it is thrown.
    /// </summary>
    public async Task<ArchiveEntryRead> ReadTextAsync(ArchiveContents contents, string archivePath, long maxBytes)
    {
        var path = ArchiveContents.Normalise(archivePath);
        if (contents.IsEncrypted) return new ArchiveEntryRead(ArchiveEntryReadKind.Encrypted, path, 0);
        if (contents.FileAt(path) is not { } entry) return new ArchiveEntryRead(ArchiveEntryReadKind.Missing, path, 0);
        if (entry.Size > maxBytes) return new ArchiveEntryRead(ArchiveEntryReadKind.TooLarge, path, entry.Size);

        var bytes = await vfs.ReadAllBytesAsync(EntryPath(path));
        return LooksBinary(bytes)
            ? new ArchiveEntryRead(ArchiveEntryReadKind.Binary, path, bytes.LongLength)
            : new ArchiveEntryRead(ArchiveEntryReadKind.Text, path, bytes.LongLength, DecodeText(bytes));
    }

    /// <summary>A free path beside the archive named <paramref name="stem"/> + <paramref name="extension"/>, numbered " (1)",
    /// " (2)"… when that name is taken.</summary>
    private async Task<string> FreeSiblingAsync(string stem, string extension)
    {
        var folder = System.IO.Path.GetDirectoryName(Path) ?? ".";
        var destination = System.IO.Path.Combine(folder, stem + extension);
        for (var n = 1; await vfs.ExistsAsync(destination); n++)
            destination = System.IO.Path.Combine(folder, $"{stem} ({n}){extension}");
        return destination;
    }

    /// <summary>Writes a new zip beside the archive through <paramref name="transcode"/>: nothing appears there unless it is written
    /// whole.</summary>
    private async Task<string> TranscodeAsync(string stem, Action<Stream, Stream> transcode)
    {
        var destination = await FreeSiblingAsync(stem, ".zip");
        await using var source = await vfs.OpenReadAsync(Path, ReadIntent.Random);
        await using var write = await vfs.BeginWriteAsync(destination, WriteMode.CreateNew);
        transcode(source, write.Content);
        await write.CommitAsync(default);
        return destination;
    }

    /// <summary>True when <paramref name="source"/> is a file the file system can read — a folder or nothing at all is not.</summary>
    private async Task<bool> IsFileAsync(string source)
    {
        try { return await vfs.GetEntryAsync(source) is { IsDirectory: false }; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException) { return false; }
    }

    /// <summary>A NUL byte in the first several KB: an archived text file has none.</summary>
    private static bool LooksBinary(byte[] bytes)
    {
        var n = Math.Min(bytes.Length, 8000);
        for (var i = 0; i < n; i++) if (bytes[i] == 0) return true;
        return false;
    }

    /// <summary>UTF-8, a leading BOM dropped so it does not surface as a stray character.</summary>
    private static string DecodeText(byte[] bytes)
    {
        var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        return Encoding.UTF8.GetString(bytes, start, bytes.Length - start);
    }
}
