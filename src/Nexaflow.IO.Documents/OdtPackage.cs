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

    /// <summary>The settings part: how the document is shown — whether its tracked changes are — read after the content.</summary>
    public const string Settings = "settings.xml";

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
        string? styles = null, content = null, settings = null;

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
                else if (entry.FullName == Settings) settings = Decoded(read);
            }
        }

        return content is null
            ? throw new InvalidDataException($"{Path.GetFileName(package)} is not an OpenDocument: it holds no {Content}.")
            : Joined(styles, content, settings);
    }

    /// <summary>
    /// The text a package's bytes are read as — its styles part followed by its content part — without laying anything out: what folder
    /// search reads. Null where it holds no content part.
    /// </summary>
    /// <exception cref="InvalidDataException">It is no zip.</exception>
    public static string? Read(byte[] bytes)
    {
        using var zip = Opened(bytes, "the package");

        string? styles = null, content = null, settings = null;
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName == Styles) styles = Decoded(ReadNow(entry));
            else if (entry.FullName == Content) content = Decoded(ReadNow(entry));
            else if (entry.FullName == Settings) settings = Decoded(ReadNow(entry));
        }

        return content is null ? null : Joined(styles, content, settings);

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
        var (styles, content, settings) = Parts(text);
        var root = Path.GetFullPath(folder);

        await vfs.WriteAllBytesAsync(Path.Combine(root, Content), Utf8.GetBytes(content), ct);
        if (styles is not null) await vfs.WriteAllBytesAsync(Path.Combine(root, Styles), Utf8.GetBytes(styles), ct);
        if (settings is not null) await vfs.WriteAllBytesAsync(Path.Combine(root, Settings), Utf8.GetBytes(settings), ct);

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
    /// The parts <paramref name="text"/> holds, as <see cref="Read(byte[])"/> joins them: its styles part where it opens with one, its content,
    /// and its settings part where one follows the content — each with the XML declaration written before it. A text that is one document —
    /// a flat one — is all content.
    /// <para>
    /// Parted where each part's root element starts, not where the one before it ends: a part written broken — a styles part cut short —
    /// keeps to itself, rather than taking the parts after it in with it.
    /// </para>
    /// </summary>
    public static OdtTextParts Parts(string text)
    {
        var content = Opening(text, "document-content", 0);
        if (content < 0) return Unnamed(text);

        var start = Declared(text, content);
        var settings = Opening(text, "document-settings", content);
        var stop = settings < 0 ? text.Length : Declared(text, settings);

        return new OdtTextParts(start > 0 ? text[..start] : null, text[start..stop], stop < text.Length ? text[stop..] : null);
    }

    /// <summary>
    /// The parts of a text holding no content part by name — a flat document, or a package whose content is no OpenDocument: its styles part
    /// where it opens with one, parted where that ends, and the rest its content.
    /// </summary>
    private static OdtTextParts Unnamed(string text)
    {
        foreach (var part in ContentPart.Of(OdtParser.Parse(text)).Children)
        {
            if (part.Kind != OdtKinds.Element) continue;

            var name = part.Children.FirstOrDefault(child => child.Kind == OdtKinds.Tag)?.Children.FirstOrDefault(child => child.Kind == OdtKinds.Name)?.Text;
            if (name is null || !(name == "document-styles" || name.EndsWith(":document-styles", StringComparison.Ordinal))) break;

            var end = part.End;
            while (end < text.Length && text[end] != '<') end++;

            return new OdtTextParts(text[..end], text[end..], null);
        }

        return new OdtTextParts(null, text, null);
    }

    /// <summary>Where the first root element named <paramref name="local"/> — under whatever prefix — opens at or after <paramref name="from"/>, or less than nought.</summary>
    private static int Opening(string text, string local, int from) =>
        RootOpening(local).Match(text, from) is { Success: true } found ? found.Index : -1;

    private static System.Text.RegularExpressions.Regex RootOpening(string local) =>
        new($"<(?:[A-Za-z_][\\w.-]*:)?{local}(?=[\\s/>]|$)", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// Where the part whose root opens at <paramref name="root"/> starts: at the XML declaration written before it, where nothing but a document
    /// type, comments, instructions and space stand between the two.
    /// </summary>
    private static int Declared(string text, int root)
    {
        var before = text.LastIndexOf("<?xml", root, StringComparison.Ordinal);
        return before >= 0 && Prolog.IsMatch(text.AsSpan(before, root - before)) ? before : root;
    }

    /// <summary>An XML declaration and what may follow it before the root: a document type, comments, instructions, space.</summary>
    private static readonly System.Text.RegularExpressions.Regex Prolog = new(
        @"^<\?xml[^>]*\?>(?:\s+|<!DOCTYPE[^>\[]*(?:\[[^\]]*\])?\s*>|<!--.*?-->|<\?.*?\?>)*$",
        System.Text.RegularExpressions.RegexOptions.Singleline | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>A package's parts as one text: its styles, its content, then its settings, each where it has one.</summary>
    public static string Joined(string? styles, string content, string? settings) => (styles ?? string.Empty) + content + (settings ?? string.Empty);

    /// <summary>
    /// The package <paramref name="bytes"/> is — refused where it is no package, or where its manifest says its parts are encrypted: a document
    /// protected by a password reads as noise, and saved again would be noise for good.
    /// </summary>
    private static ZipArchive Opened(byte[] bytes, string package)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        }
        catch (InvalidDataException)
        {
            throw new InvalidDataException($"{Path.GetFileName(package)} is not an OpenDocument: it is not a package.");
        }

        if (zip.GetEntry(Manifest) is { } manifest && Encrypted(manifest))
        {
            zip.Dispose();
            throw new InvalidDataException($"{Path.GetFileName(package)} is protected by a password: its parts are encrypted, and are not opened.");
        }

        return zip;
    }

    /// <summary>Whether a manifest says any of its package's files is encrypted.</summary>
    private static bool Encrypted(ZipArchiveEntry manifest)
    {
        using var stream = manifest.Open();
        using var read = new MemoryStream();
        stream.CopyTo(read);

        return Decoded(read.ToArray()).Contains(":encryption-data", StringComparison.Ordinal);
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
