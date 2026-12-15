using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.IO.Documents.Writing;

/// <summary>
/// A part of a package written as text — a Word document's part in XML, an OpenDocument's content — read where it stands, through the file
/// system that reaches the package: a package is a folder to it and the part a file in that folder, copied out to this disk on its own the
/// first time it is reached (<see cref="IVirtualFileSystem.MaterializeFileAsync"/>). Its characters are read from that copy a block at a time
/// as something reaches them (<see cref="ContentFile"/>), so a long part costs what is read of it, never all of it held.
/// <para>
/// <strong>Written back as it was read, where nothing changed it.</strong> A save hands it what its characters now are. Where they are the
/// characters it was read as — which costs next to nothing to tell, because a part nobody edited shares every leaf it was read into — its
/// bytes are copied as they were, through the handle they were read with, which outlives the copy's name; otherwise its characters are
/// written in what it was read in, its mark first where it had one.
/// </para>
/// </summary>
public sealed class PackageTextPart
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly UnicodeEncoding Utf16 = new(bigEndian: false, byteOrderMark: false);
    private static readonly UnicodeEncoding Utf16BigEndian = new(bigEndian: true, byteOrderMark: false);

    /// <summary>The copy its characters are read from, and its bytes copied back from.</summary>
    private readonly ContentFile _file;

    private PackageTextPart(string name, ContentDocument read, Encoding encoding, bool marked, ContentFile file)
    {
        this.Name = name;
        this.Read = read;
        this.Encoding = encoding;
        this.Marked = marked;
        _file = file;
    }

    /// <summary>Its name in the package, as read from the package's root: <c>/word/document.xml</c>, <c>content.xml</c>.</summary>
    public string Name { get; }

    /// <summary>Its characters as they were read.</summary>
    public ContentDocument Read { get; }

    /// <summary>What its bytes are written in, without the mark.</summary>
    public Encoding Encoding { get; }

    /// <summary>Whether its bytes open with the mark naming their encoding.</summary>
    public bool Marked { get; }

    /// <summary>Whether it is written in UTF-16, the larger byte of each pair first or last as <see cref="Encoding"/> says.</summary>
    public bool Utf16Written => this.Encoding is UnicodeEncoding;

    /// <summary>Whether it is written in UTF-16 with the larger byte of each pair first.</summary>
    public bool BigEndian => this.Encoding.CodePage == 1201;

    /// <summary>The path of the part named <paramref name="name"/> inside <paramref name="package"/>, as the file system reaches it.</summary>
    public static string Within(string package, string name) =>
        Path.Combine(package, name.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));

    /// <summary>
    /// Where <paramref name="package"/> is read from: where it is, wherever the file system copies a file inside it out to this disk — this
    /// disk, a mount, an archive — and otherwise a copy of it put in <paramref name="folder"/>, a folder of the reader's own: a location
    /// keeps nothing on this disk to read a part of a package from.
    /// </summary>
    public static async Task<string> WhereReadAsync(IVirtualFileSystem vfs, string package, string folder, CancellationToken ct)
    {
        if (vfs.GetBacking(package) != VirtualBacking.Remote) return package;

        await vfs.CreateDirectoryAsync(folder, ct);
        var copy = Path.Combine(folder, Path.GetFileName(package));

        await using (var write = await vfs.BeginWriteAsync(copy, WriteMode.Replace, ct: ct))
        {
            await using (var read = await vfs.OpenReadAsync(package, ReadIntent.Sequential, ct)) await read.CopyToAsync(write.Content, ct);
            await write.CommitAsync(CancellationToken.None);
        }

        return copy;
    }

    /// <summary>
    /// Reads the part named <paramref name="name"/> of the package at <paramref name="package"/> — in the encoding its first bytes say, UTF-8
    /// where they say none, as XML says — taking in where each block of it lies and nothing more.
    /// </summary>
    public static async Task<PackageTextPart> ReadAsync(IVirtualFileSystem vfs, string package, string name, CancellationToken ct)
    {
        var onDisk = await vfs.MaterializeFileAsync(Within(package, name), ct);

        return await Task.Run(() =>
        {
            var (encoding, mark) = Sniffed(onDisk);
            var file = ContentFile.Open(onDisk, encoding, mark, ContentFileAccess.ReadOnly);
            file.Scan(cancel: ct);

            return new PackageTextPart(name, ContentDocument.Of(file), encoding, mark > 0, file);
        }, ct);
    }

    /// <summary>
    /// Writes the part, as <paramref name="now"/> says its characters are, to <paramref name="into"/>: its bytes as they were read where those
    /// are still its characters, and otherwise its characters in what it was read in.
    /// </summary>
    public void WriteTo(Stream into, ContentDocument now, CancellationToken ct)
    {
        if (now.Equals(this.Read))
        {
            _file.WriteBytesTo(into, ct);
            return;
        }

        Written(into, now, this.Encoding, this.Marked, ct);
    }

    /// <summary>
    /// <paramref name="characters"/> written to <paramref name="into"/> in <paramref name="encoding"/>, the mark naming it first where
    /// <paramref name="marked"/> — a stretch at a time, as the document holds them, so nothing of it is held whole to be written.
    /// </summary>
    public static void Written(Stream into, ContentDocument characters, Encoding encoding, bool marked, CancellationToken ct)
    {
        if (marked) into.Write(MarkOf(encoding));

        const int Stretch = 4096;
        var encoder = encoding.GetEncoder();
        var bytes = new byte[encoding.GetMaxByteCount(Stretch)];

        foreach (var chunk in characters.Chunks())
        {
            ct.ThrowIfCancellationRequested();

            for (var rest = chunk.Span; rest.Length > 0;)
            {
                var taken = rest[..Math.Min(rest.Length, Stretch)];
                into.Write(bytes, 0, encoder.GetBytes(taken, bytes, flush: false));
                rest = rest[taken.Length..];
            }
        }

        into.Write(bytes, 0, encoder.GetBytes(ReadOnlySpan<char>.Empty, bytes, flush: true));
    }

    /// <summary>The encoding a part is written in: UTF-16 with the larger byte first or last, or UTF-8 — none of them with a mark of its own.</summary>
    public static Encoding EncodingOf(bool utf16, bool bigEndian) => !utf16 ? Utf8 : bigEndian ? Utf16BigEndian : Utf16;

    /// <summary>The mark naming <paramref name="encoding"/>, which a part written with one opens with.</summary>
    private static byte[] MarkOf(Encoding encoding) => encoding switch
    {
        UnicodeEncoding when encoding.CodePage == 1201 => [0xFE, 0xFF],
        UnicodeEncoding => [0xFF, 0xFE],
        _ => [0xEF, 0xBB, 0xBF],
    };

    /// <summary>
    /// What a part's first bytes say it is written in, and how many bytes its mark takes: the mark of UTF-8 or of UTF-16 either way round, or
    /// a <c>&lt;</c> written in UTF-16 with no mark, and otherwise UTF-8.
    /// </summary>
    [LocalDiskOnly("a part of a package the file system has copied out to this disk to be read")]
    private static (Encoding Encoding, int Mark) Sniffed(string onDisk)
    {
        Span<byte> head = stackalloc byte[3];
        int read;
        using (var stream = new FileStream(onDisk, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);

        ReadOnlySpan<byte> bytes = head[..read];

        if (bytes is [0xEF, 0xBB, 0xBF, ..]) return (Utf8, 3);
        if (bytes is [0xFF, 0xFE, ..]) return (Utf16, 2);
        if (bytes is [0xFE, 0xFF, ..]) return (Utf16BigEndian, 2);
        if (bytes is [(byte)'<', 0, ..]) return (Utf16, 0);
        if (bytes is [0, (byte)'<', ..]) return (Utf16BigEndian, 0);

        return (Utf8, 0);
    }
}
