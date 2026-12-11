using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt;

namespace Nexaflow.IO.Documents;

/// <summary>
/// An OpenDocument package (*.odt): a zip holding the document's parts — its content, its styles, its pictures, its manifest — under a
/// first entry naming what it is, stored as it is so it can be read without unzipping anything.
/// <para>
/// <strong>Worked on unpacked, as the text the document is read as.</strong> <see cref="UnpackAsync"/> lays every entry out in a folder and
/// gives the styles part followed by the content part as one text — what the <c>odt</c> language reads, and what the document's pictures
/// are found beside. <see cref="PackAsync"/> cuts the text where the styles part's root element ends, writes each part back, and zips the
/// folder again: the <c>mimetype</c> entry first and stored, every other entry as it was laid out.
/// </para>
/// </summary>
public static class OdtPackage
{
    /// <summary>The extensions a package is written with: a text, and a text template.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".odt", ".ott"];

    /// <summary>The entry naming what a package is, first in it.</summary>
    public const string MimeType = "mimetype";

    /// <summary>What an OpenDocument text says it is.</summary>
    public const string TextType = "application/vnd.oasis.opendocument.text";

    /// <summary>What an OpenDocument text template's package says it is.</summary>
    public const string TemplateType = "application/vnd.oasis.opendocument.text-template";

    /// <summary>What a package written to <paramref name="package"/> says it is: a template for an <c>.ott</c>, else a text.</summary>
    public static string MimeTypeOf(string package) =>
        string.Equals(Path.GetExtension(package), ".ott", StringComparison.OrdinalIgnoreCase) ? TemplateType : TextType;

    /// <summary>The entry holding the document's text.</summary>
    public const string Content = "content.xml";

    /// <summary>The entry holding the styles every part shares.</summary>
    public const string Styles = "styles.xml";

    /// <summary>Where a package's manifest is.</summary>
    public const string Manifest = "META-INF/manifest.xml";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Whether <paramref name="path"/> names a package.</summary>
    public static bool Names(string path) => Extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Lays the package at <paramref name="package"/> — wherever <paramref name="vfs"/> reaches it — out in <paramref name="folder"/>, and gives
    /// its styles part followed by its content part. An entry that would land outside the folder is not written.
    /// </summary>
    /// <exception cref="InvalidDataException">It is no zip, or holds no content part.</exception>
    public static async Task<string> UnpackAsync(IVirtualFileSystem vfs, string package, string folder, CancellationToken ct = default)
    {
        var root = Path.GetFullPath(folder);
        await vfs.CreateDirectoryAsync(root, ct);

        var bytes = await vfs.ReadAllBytesAsync(package, ct);
        string? styles = null, content = null;

        using (var zip = Opened(bytes, package))
        {
            foreach (var entry in zip.Entries)
            {
                var target = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;

                if (entry.FullName.EndsWith('/'))
                {
                    await vfs.CreateDirectoryAsync(target, ct);
                    continue;
                }

                var read = await Read(entry, ct);
                await vfs.CreateDirectoryAsync(Path.GetDirectoryName(target)!, ct);
                await vfs.WriteAllBytesAsync(target, read, ct);

                if (entry.FullName == Styles) styles = Decoded(read);
                else if (entry.FullName == Content) content = Decoded(read);
            }
        }

        return content is null
            ? throw new InvalidDataException($"{Path.GetFileName(package)} is not an OpenDocument: it holds no {Content}.")
            : (styles ?? string.Empty) + content;
    }

    /// <summary>
    /// The text a package's bytes are read as — its styles part followed by its content part — without laying anything out: what folder
    /// search reads. Null where it holds no content part.
    /// </summary>
    /// <exception cref="InvalidDataException">It is no zip.</exception>
    public static string? Read(byte[] bytes)
    {
        using var zip = Opened(bytes, "the package");

        string? styles = null, content = null;
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName == Styles) styles = Decoded(ReadNow(entry));
            else if (entry.FullName == Content) content = Decoded(ReadNow(entry));
        }

        return content is null ? null : (styles ?? string.Empty) + content;

        static byte[] ReadNow(ZipArchiveEntry entry)
        {
            using var stream = entry.Open();
            using var read = new MemoryStream();
            stream.CopyTo(read);

            return read.ToArray();
        }
    }

    /// <summary>
    /// Writes <paramref name="text"/> — the styles part followed by the content part, the rest of the package laid out in
    /// <paramref name="folder"/> — as the package <paramref name="package"/>, put in place whole, so a save that fails leaves it as it was. It
    /// names no file it could not find: everything it holds is in the folder.
    /// </summary>
    public static async Task<IReadOnlyList<string>> PackAsync(IVirtualFileSystem vfs, string text, string folder, string package, CancellationToken ct = default)
    {
        var (styles, content) = Parts(text);
        var root = Path.GetFullPath(folder);

        await vfs.WriteAllBytesAsync(Path.Combine(root, Content), Utf8.GetBytes(content), ct);
        if (styles is not null) await vfs.WriteAllBytesAsync(Path.Combine(root, Styles), Utf8.GetBytes(styles), ct);

        using var packed = new MemoryStream();

        using (var zip = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
        {
            // What the package is goes first, stored as it is, as ODF asks of every package: what the file it is written to is named as — a text
            // saved as a template is a template — and its manifest says the same of it.
            var type = MimeTypeOf(package);
            await Written(zip, MimeType, Encoding.ASCII.GetBytes(type), CompressionLevel.NoCompression, ct);

            foreach (var file in await FilesAsync(vfs, root, root, ct))
            {
                if (file == MimeType) continue;

                var bytes = await vfs.ReadAllBytesAsync(Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar)), ct);
                await Written(zip, file, file == Manifest ? Typed(bytes, type) : bytes, CompressionLevel.Optimal, ct);
            }
        }

        await vfs.ReplaceAsync(package, packed.ToArray(), ct);
        return [];
    }

    /// <summary>
    /// <paramref name="text"/> cut into the styles part and the content part, where the styles part's root element ends and the white space after
    /// it — or, where no styles part leads it, the content part alone.
    /// </summary>
    public static (string? Styles, string Content) Parts(string text)
    {
        foreach (var part in ContentPart.Of(OdtParser.Parse(text)).Children)
        {
            if (part.Kind != OdtKinds.Element) continue;

            var name = part.Children.FirstOrDefault(child => child.Kind == OdtKinds.Tag)?.Children.FirstOrDefault(child => child.Kind == OdtKinds.Name)?.Text;
            if (name is null || !(name == "document-styles" || name.EndsWith(":document-styles", StringComparison.Ordinal))) return (null, text);

            var end = part.End;
            while (end < text.Length && text[end] != '<') end++;

            return (text[..end], text[end..]);
        }

        return (null, text);
    }

    private static ZipArchive Opened(byte[] bytes, string package)
    {
        try
        {
            return new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        }
        catch (InvalidDataException)
        {
            throw new InvalidDataException($"{Path.GetFileName(package)} is not an OpenDocument: it is not a package.");
        }
    }

    private static async Task<byte[]> Read(ZipArchiveEntry entry, CancellationToken ct)
    {
        await using var stream = entry.Open();
        using var read = new MemoryStream();
        await stream.CopyToAsync(read, ct);

        return read.ToArray();
    }

    private static async Task Written(ZipArchive zip, string name, byte[] bytes, CompressionLevel level, CancellationToken ct)
    {
        var entry = zip.CreateEntry(name, level);
        await using var stream = entry.Open();
        await stream.WriteAsync(bytes, ct);
    }

    /// <summary>A part's bytes as the text they are: in the encoding their mark names, else UTF-8 as XML says.</summary>
    private static string Decoded(byte[] bytes)
    {
        if (bytes.AsSpan().StartsWith(Encoding.UTF8.GetPreamble())) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.AsSpan().StartsWith(Encoding.Unicode.GetPreamble())) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.AsSpan().StartsWith(Encoding.BigEndianUnicode.GetPreamble())) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);

        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary>A manifest saying the package it is in is <paramref name="type"/>: its entry for the package itself made so, all else as it was.</summary>
    private static byte[] Typed(byte[] manifest, string type)
    {
        var said = Decoded(manifest);
        var entry = System.Text.RegularExpressions.Regex.Match(said, "<manifest:file-entry\\b[^>]*manifest:full-path=\"/\"[^>]*>");
        if (!entry.Success) return manifest;

        var typed = System.Text.RegularExpressions.Regex.Replace(entry.Value, "manifest:media-type=\"[^\"]*\"", $"manifest:media-type=\"{type}\"");
        return typed == entry.Value ? manifest : Utf8.GetBytes(string.Concat(said.AsSpan(0, entry.Index), typed, said.AsSpan(entry.Index + entry.Length)));
    }

    /// <summary>Every file under <paramref name="folder"/>, by its path from <paramref name="root"/> as a package names it.</summary>
    internal static async Task<List<string>> FilesAsync(IVirtualFileSystem vfs, string root, string folder, CancellationToken ct)
    {
        var files = new List<string>();
        var entries = new List<LocationEntry>();
        await foreach (var entry in vfs.EnumerateAsync(folder, ct)) entries.Add(entry);

        foreach (var entry in entries.OrderBy(entry => entry.Name, StringComparer.Ordinal))
        {
            var path = Path.Combine(folder, entry.Name);

            if (entry.IsDirectory) files.AddRange(await FilesAsync(vfs, root, path, ct));
            else files.Add(Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'));
        }

        // The manifest and the parts first after what the package is, as an office suite writes them, then the rest.
        return [.. files.OrderBy(file => file switch { "META-INF/manifest.xml" => 0, Content => 1, Styles => 2, _ => 3 })];
    }
}
