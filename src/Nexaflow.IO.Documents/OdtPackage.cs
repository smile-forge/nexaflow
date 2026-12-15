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
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.IO.Documents;

/// <summary>
/// An OpenDocument package (*.odt): a zip holding the document's parts — its content, its styles, its pictures, its manifest — under a
/// first entry naming what it is, stored as it is so it can be read without unzipping anything.
/// <para>
/// <strong>Read where it stands, as the text the document is read as.</strong> A package is a folder to the file system, so nothing of it is
/// laid out anywhere: <see cref="UnpackAsync"/> gives the styles part, the content part and the settings part as one text, each read a block
/// at a time as it is reached (<see cref="PackageTextPart"/>) — what the <c>odt</c> language reads — and the document's pictures are read
/// from inside the package. <see cref="PackAsync"/> parts the text where each part's root element starts, and writes the package whole: the
/// <c>mimetype</c> entry first and stored, each part as the text now says it — as it was read, where nothing changed it — and every other
/// entry as it was.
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
    /// Reads the package at <paramref name="package"/> — wherever <paramref name="vfs"/> reaches it — as its styles part, its content part and its
    /// settings part, each read where it stands; the files it names are read from inside it. <paramref name="folder"/> is a folder of the
    /// reader's own, where a package nothing on this disk holds is copied to be read.
    /// </summary>
    /// <exception cref="InvalidDataException">It is no zip, holds no content part, or its parts are encrypted.</exception>
    public static async Task<WritingUnpacked> UnpackAsync(IVirtualFileSystem vfs, string package, string folder, CancellationToken ct = default)
    {
        var source = await PackageTextPart.WhereReadAsync(vfs, package, folder, ct);

        List<string> files;
        try
        {
            files = await FilesAsync(vfs, source, source, ct);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or NotSupportedException)
        {
            throw new InvalidDataException($"{Path.GetFileName(package)} is not an OpenDocument: it is not a package.", error);
        }

        if (files.Contains(Manifest) && Encrypted(await vfs.ReadAllBytesAsync(PackageTextPart.Within(source, Manifest), ct)))
            throw new InvalidDataException($"{Path.GetFileName(package)} is protected by a password: its parts are encrypted, and are not opened.");

        if (!files.Contains(Content)) throw new InvalidDataException($"{Path.GetFileName(package)} is not an OpenDocument: it holds no {Content}.");

        var parts = new List<PackageTextPart>(3);
        foreach (var name in new[] { Styles, Content, Settings })
            if (files.Contains(name)) parts.Add(await PackageTextPart.ReadAsync(vfs, source, name, ct));

        return new WritingUnpacked(ContentDocument.Joined([.. parts.Select(part => part.Read)]), source, parts);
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
    }

    /// <summary>
    /// Writes <paramref name="document"/> — the styles part, the content part and the settings part, read as <paramref name="read"/>, the rest of
    /// the package under <paramref name="folder"/> — as the package <paramref name="package"/>, put in place whole, so a save that fails leaves
    /// it as it was. A part nothing changed is written as the bytes it was read from. It names no file it could not find: everything it holds is
    /// in the folder.
    /// </summary>
    public static async Task<IReadOnlyList<string>> PackAsync(IVirtualFileSystem vfs, ContentDocument document, IReadOnlyList<PackageTextPart> read, string folder,
                                                              string package, CancellationToken ct = default)
    {
        var (content, settings) = Cut(document);
        var texts = new Dictionary<string, (int Start, int End)>(StringComparer.Ordinal) { [Content] = (content, settings) };
        if (content > 0) texts[Styles] = (0, content);
        if (settings < document.Length) texts[Settings] = (settings, document.Length);

        var files = await vfs.ExistsAsync(folder, ct) ? await FilesAsync(vfs, folder, folder, ct) : [];
        var type = MimeTypeOf(package);

        await using var write = await vfs.BeginWriteAsync(package, WriteMode.Replace, ct: ct);
        using (var zip = new ZipArchive(write.Content, ZipArchiveMode.Create, leaveOpen: true))
        {
            // What the package is goes first, stored as it is, as ODF asks of every package: what the file it is written to is named as — a text
            // saved as a template is a template — and its manifest says the same of it.
            await Written(zip, MimeType, Encoding.ASCII.GetBytes(type), CompressionLevel.NoCompression, ct);

            foreach (var file in Ordered(files.Union(texts.Keys)))
            {
                if (file == MimeType) continue;

                if (texts.TryGetValue(file, out var said))
                {
                    var now = document.Stretch(said.Start, said.End - said.Start);
                    var wasRead = read.FirstOrDefault(part => part.Name == file);

                    await using var entry = zip.CreateEntry(file, CompressionLevel.Optimal).Open();
                    await Task.Run(() =>
                    {
                        if (wasRead is not null) wasRead.WriteTo(entry, now, ct);
                        else PackageTextPart.Written(entry, now, Utf8, marked: false, ct);
                    }, ct);

                    continue;
                }

                var path = PackageTextPart.Within(folder, file);
                if (file == Manifest)
                {
                    await Written(zip, file, Typed(await vfs.ReadAllBytesAsync(path, ct), type), CompressionLevel.Optimal, ct);
                    continue;
                }

                await using var copied = zip.CreateEntry(file, CompressionLevel.Optimal).Open();
                await using var from = await vfs.OpenReadAsync(path, ReadIntent.Sequential, ct);
                await from.CopyToAsync(copied, ct);
            }
        }

        await write.CommitAsync(CancellationToken.None);
        return [];
    }

    /// <summary>
    /// The parts <paramref name="text"/> holds, as <see cref="Read(byte[])"/> joins them: its styles part where it opens with one, its content,
    /// and its settings part where one follows the content — each with the XML declaration written before it. A text that is one document —
    /// a flat one — is all content.
    /// </summary>
    public static OdtTextParts Parts(string text)
    {
        var (content, settings) = Cut(ContentDocument.Of(text));

        return new OdtTextParts(content > 0 ? text[..content] : null, text[content..settings], settings < text.Length ? text[settings..] : null);
    }

    /// <summary>Where the content part of <paramref name="text"/> starts and ends, as <see cref="Parts"/> parts it.</summary>
    public static (int Start, int End) ContentOf(ContentDocument text) => Cut(text);

    /// <summary>
    /// Where <paramref name="text"/>'s content part starts, and where its settings part starts — its end, where it has none.
    /// <para>
    /// Parted where each part's root element starts, not where the one before it ends: a part written broken — a styles part cut short —
    /// keeps to itself, rather than taking the parts after it in with it. Found by searching the text, so a part is read only as far as finding
    /// where the next starts takes.
    /// </para>
    /// </summary>
    private static (int Content, int Settings) Cut(ContentDocument text)
    {
        var content = Opening(text, "document-content", 0);
        if (content < 0) return (StylesEnd(text.ToString()), text.Length);

        var start = Declared(text, content, 0);
        var settings = Opening(text, "document-settings", content);

        return (start, settings < 0 ? text.Length : Declared(text, settings, content));
    }

    /// <summary>
    /// Where the styles part of a text holding no content part by name ends — a flat document, or a package whose content is no OpenDocument:
    /// where a styles root it opens with closes, and nought where it opens with none.
    /// </summary>
    private static int StylesEnd(string text)
    {
        foreach (var part in ContentPart.Of(OdtParser.Parse(text)).Children)
        {
            if (part.Kind != OdtKinds.Element) continue;

            var name = part.Children.FirstOrDefault(child => child.Kind == OdtKinds.Tag)?.Children.FirstOrDefault(child => child.Kind == OdtKinds.Name)?.Text;
            if (name is null || !(name == "document-styles" || name.EndsWith(":document-styles", StringComparison.Ordinal))) break;

            var end = part.End;
            while (end < text.Length && text[end] != '<') end++;

            return end;
        }

        return 0;
    }

    /// <summary>
    /// Where the first root element named <paramref name="local"/> — under whatever prefix — opens at or after <paramref name="from"/>, or less
    /// than nought: a <c>&lt;</c>, a prefix and its colon where it has one, the name, and then a space, a <c>/</c>, a <c>&gt;</c> or the end.
    /// </summary>
    private static int Opening(ContentDocument text, string local, int from)
    {
        for (var at = text.IndexOf(local, from); at >= 0; at = text.IndexOf(local, at + 1))
        {
            var after = at + local.Length;
            if (after < text.Length && !(char.IsWhiteSpace(text[after]) || text[after] is '/' or '>')) continue;

            if (at > 0 && text[at - 1] == '<') return at - 1;
            if (at == 0 || text[at - 1] != ':') continue;

            var prefix = at - 1;
            while (prefix > 0 && (char.IsLetterOrDigit(text[prefix - 1]) || text[prefix - 1] is '_' or '.' or '-')) prefix--;

            if (prefix < at - 1 && prefix > 0 && text[prefix - 1] == '<' && (char.IsAsciiLetter(text[prefix]) || text[prefix] == '_')) return prefix - 1;
        }

        return -1;
    }

    /// <summary>
    /// Where the part whose root opens at <paramref name="root"/> starts: at the XML declaration written before it, where nothing but a document
    /// type, comments, instructions and space stand between the two — looked for back from the root no further than <paramref name="floor"/>.
    /// </summary>
    private static int Declared(ContentDocument text, int root, int floor)
    {
        for (var reach = 1024; ; reach *= 2)
        {
            var from = Math.Max(floor, root - reach);
            var before = text.Slice(from, root - from);
            var declared = before.LastIndexOf("<?xml", StringComparison.Ordinal);

            if (declared >= 0) return Prolog.IsMatch(before.AsSpan(declared)) ? from + declared : root;
            if (from == floor) return root;
        }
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

        if (zip.GetEntry(Manifest) is { } manifest && Encrypted(ReadNow(manifest)))
        {
            zip.Dispose();
            throw new InvalidDataException($"{Path.GetFileName(package)} is protected by a password: its parts are encrypted, and are not opened.");
        }

        return zip;
    }

    /// <summary>Whether a manifest says any of its package's files is encrypted.</summary>
    private static bool Encrypted(byte[] manifest) => Decoded(manifest).Contains(":encryption-data", StringComparison.Ordinal);

    private static byte[] ReadNow(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var read = new MemoryStream();
        stream.CopyTo(read);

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

        return Ordered(files);
    }

    /// <summary>The manifest and the parts first after what the package is, as an office suite writes them, then the rest — each in the order it came.</summary>
    private static List<string> Ordered(IEnumerable<string> files) =>
        [.. files.OrderBy(file => file switch { Manifest => 0, Content => 1, Styles => 2, _ => 3 })];
}
