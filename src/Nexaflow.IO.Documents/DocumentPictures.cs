using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading.Tasks;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.IO.Documents;

/// <summary>
/// The pictures a document names, read through the file system from beside it: a name relative to the document's folder, a rooted
/// path or a <c>file:</c> URL — wherever the file system reaches, an archive or a location as well as this disk.
/// <para>
/// A picture is asked for while the page is laid out, which nothing may wait on. One on a disk this machine reads as its own is
/// read then, and read again once the file has changed; one in an archive or on a location is fetched, and <see cref="Arrived"/>
/// says when it has come. What was fetched is kept for as long as the document is shown.
/// </para>
/// </summary>
/// <param name="files">The file system the document is read through.</param>
/// <param name="folder">The folder the document is in, which a relative name is read against; null where it has none.</param>
public sealed class DocumentPictures(IVirtualFileSystem files, string? folder) : IContentPictures
{
    /// <summary>A picture read from disk, and the file as it stood when it was.</summary>
    private sealed record Read(DateTime Modified, long Size, byte[] Bytes);

    private readonly ConcurrentDictionary<string, Read> _read = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, Lazy<Task<byte[]?>>> _fetched = new(StringComparer.OrdinalIgnoreCase);

    public event EventHandler? Arrived;

    public byte[]? Named(string named)
    {
        if (Where(named, folder) is not { } path) return null;

        return files.GetBacking(path) is VirtualBacking.Real or VirtualBacking.PassThrough ? FromDisk(path) : Fetched(path);
    }

    /// <summary>
    /// The path a picture's name means, or null where it means none this reads: a <c>file:</c> URL, a rooted path, or a path read
    /// against the document's <paramref name="folder"/>, its escapes undone. Anything else — <c>http</c>, <c>data</c> — is somewhere
    /// this does not go.
    /// </summary>
    public static string? Where(string? named, string? folder)
    {
        if (string.IsNullOrWhiteSpace(named)) return null;

        if (Uri.TryCreate(named, UriKind.Absolute, out var whole)) return whole.IsFile ? whole.LocalPath : null;

        if (Path.IsPathRooted(named)) return named;

        if (string.IsNullOrEmpty(folder)) return null;

        var beside = Path.Combine(folder, Uri.UnescapeDataString(named));

        return Path.IsPathFullyQualified(beside) ? Path.GetFullPath(beside) : beside;
    }

    private byte[]? FromDisk(string path)
    {
        try
        {
            if (files.GetEntryInfo(path) is not { IsDirectory: false } entry) return null;
            if (_read.TryGetValue(path, out var kept) && kept.Modified == entry.Modified && kept.Size == entry.Size) return kept.Bytes;

            var bytes = files.ReadAllBytes(path);
            _read[path] = new Read(entry.Modified, entry.Size, bytes);

            return bytes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private byte[]? Fetched(string path)
    {
        var fetching = _fetched.GetOrAdd(path, at => new Lazy<Task<byte[]?>>(() => Fetch(at))).Value;

        return fetching.IsCompletedSuccessfully ? fetching.Result : null;
    }

    /// <summary>Fetches <paramref name="path"/> off the thread that asked, and says so once its bytes are here to answer with.</summary>
    private Task<byte[]?> Fetch(string path)
    {
        var fetching = Task.Run(() => FetchAsync(path));

        fetching.ContinueWith(done =>
        {
            if (done.Result is not null) Arrived?.Invoke(this, EventArgs.Empty);
        }, TaskContinuationOptions.OnlyOnRanToCompletion);

        return fetching;
    }

    private async Task<byte[]?> FetchAsync(string path)
    {
        try
        {
            await using var read = await files.OpenReadAsync(path, ReadIntent.Whole);
            using var whole = new MemoryStream();
            await read.CopyToAsync(whole);

            return whole.ToArray();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return null;
        }
    }
}
