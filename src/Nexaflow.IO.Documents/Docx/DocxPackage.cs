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
using Nexaflow.Markdown.Docx;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.IO.Documents.Docx;

/// <summary>
/// A Word document (<c>.docx</c>) as the text the <c>docx</c> language reads (<see cref="DocxParser"/>), and back: every part of the package
/// written in XML held in the text, each behind the line naming it. A package is a folder to the file system, so nothing of it is laid out
/// anywhere: each part is read where it stands, a block at a time as it is reached (<see cref="PackageTextPart"/>), and every other part — a
/// picture, an embedded workbook, a font — is read from inside the package by its name when the document asks for it.
/// <para>
/// A package is reached the way any archive is — in a folder, in a zip, on a location — and written back through it, whole.
/// </para>
/// </summary>
public static class DocxPackage
{
    /// <summary>A Word document's extension.</summary>
    public const string Extension = ".docx";

    /// <summary>The extensions of what Word writes as such a package: a document, one with macros, and their templates.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".docx", ".dotx"];

    private const string ContentTypes = "/[Content_Types].xml";

    /// <summary>Whether <paramref name="path"/> names a Word package.</summary>
    public static bool Names(string path) => Extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Reads the package at <paramref name="package"/> — wherever <paramref name="vfs"/> reaches it — as the text of every part written in
    /// XML, each behind the line naming it, read where it stands; the files it names are read from inside it. <paramref name="folder"/> is a
    /// folder of the reader's own, where a package nothing on this disk holds is copied to be read.
    /// </summary>
    /// <exception cref="InvalidDataException">It is no package: it says nothing of what its parts are.</exception>
    public static async Task<WritingUnpacked> UnpackAsync(IVirtualFileSystem vfs, string package, string folder, CancellationToken ct = default)
    {
        var source = await PackageTextPart.WhereReadAsync(vfs, package, folder, ct);

        var entries = new List<(string Name, string Path)>();
        try
        {
            await GatherAsync(vfs, source, string.Empty, entries, ct);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or NotSupportedException)
        {
            throw new InvalidDataException($"{Path.GetFileName(package)} is not a Word document: {error.Message}", error);
        }

        var typesName = entries.Select(entry => entry.Name).FirstOrDefault(name => string.Equals(name, ContentTypes, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException($"{Path.GetFileName(package)} is not a Word document: it says nothing of what its parts are.");

        var types = await PackageTextPart.ReadAsync(vfs, source, typesName, ct);
        var kinds = DocxContentTypes.Read(types.Read.ToString());

        var parts = new List<PackageTextPart>();
        foreach (var name in entries.Select(entry => entry.Name).Where(kinds.IsXml).OrderBy(name => Rank(name, kinds)).ThenBy(name => name, StringComparer.Ordinal))
        {
            var part = ReferenceEquals(name, typesName) ? types : await PackageTextPart.ReadAsync(vfs, source, name, ct);
            if (part.Read.IndexOf("\n" + DocxPackageText.Opening) >= 0)
                throw new InvalidDataException($"The part {name} holds the line a Word document's parts are named by, and cannot be held as text.");

            parts.Add(part);
        }

        var pieces = new List<ContentDocument>(parts.Count * 2);
        foreach (var part in parts)
        {
            pieces.Add(ContentDocument.Of(DocxPackageText.Header(part.Name, BytesOf(part), first: pieces.Count == 0)));
            pieces.Add(part.Read);
        }

        return new WritingUnpacked(ContentDocument.Joined(pieces), source, parts);
    }

    /// <summary>Every file under <paramref name="from"/>, by its name in the package — <c>/word/document.xml</c> — and where it is.</summary>
    private static async Task GatherAsync(IVirtualFileSystem vfs, string from, string named, List<(string, string)> into, CancellationToken ct)
    {
        var found = new List<LocationEntry>();
        await foreach (var entry in vfs.EnumerateAsync(from, ct)) found.Add(entry);

        foreach (var entry in found)
        {
            var path = Path.Combine(from, entry.Name);
            var name = named + "/" + entry.Name;
            if (entry.IsDirectory) await GatherAsync(vfs, path, name, into, ct);
            else into.Add((name, path));
        }
    }

    /// <summary>
    /// Where a part stands in the text: what says what the parts are first, then what the document is and how its parts relate, the document,
    /// what sets it, what goes round it — and the rest after, by name.
    /// </summary>
    private static int Rank(string name, DocxContentTypes kinds)
    {
        if (string.Equals(name, ContentTypes, StringComparison.OrdinalIgnoreCase)) return 0;
        if (name.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)) return name.StartsWith("/_rels/", StringComparison.OrdinalIgnoreCase) ? 1 : 3;

        var type = kinds.TypeOf(name) ?? string.Empty;
        // The main document last: what is typed in its body moves nothing written after it, so every other part reads as it did.
        if (type.Contains("document.main", StringComparison.Ordinal) || type.Contains("template.main", StringComparison.Ordinal)) return 7;
        if (type.Contains(".styles", StringComparison.Ordinal) || type.Contains(".numbering", StringComparison.Ordinal)
            || type.Contains(".settings", StringComparison.Ordinal) || type.Contains(".theme", StringComparison.Ordinal)
            || type.Contains(".fontTable", StringComparison.Ordinal)) return 4;
        if (type.Contains(".header", StringComparison.Ordinal) || type.Contains(".footer", StringComparison.Ordinal)
            || type.Contains("notes", StringComparison.Ordinal) || type.Contains(".comments", StringComparison.Ordinal)) return 5;

        return 6;
    }

    /// <summary>How the line naming <paramref name="part"/> says its bytes are written: as they were read.</summary>
    private static DocxPartBytes BytesOf(PackageTextPart part) =>
        (part.Marked ? DocxPartBytes.Mark : DocxPartBytes.Utf8)
        | (part.Utf16Written ? DocxPartBytes.Utf16 : DocxPartBytes.Utf8)
        | (part.BigEndian ? DocxPartBytes.BigEndian : DocxPartBytes.Utf8);

    /// <summary>
    /// Writes <paramref name="document"/> — the parts of a Word document written in XML, each behind the line naming it, read as
    /// <paramref name="read"/> — and every other file under <paramref name="folder"/> as the package <paramref name="package"/>, put in place
    /// whole, so a save that fails leaves it as it was. A part nothing changed is written as the bytes it was read from; a file the folder holds
    /// that is a part the text held when read — the package it was read from, say — is the text's to write, or to leave out. Both ends go
    /// through <paramref name="vfs"/>, a stretch at a time.
    /// </summary>
    /// <exception cref="NotSupportedException">Where the package is cannot be written — inside a disc image.</exception>
    public static async Task<IReadOnlyList<string>> PackAsync(IVirtualFileSystem vfs, ContentDocument document, IReadOnlyList<PackageTextPart> read, string folder,
                                                              string package, CancellationToken ct = default)
    {
        var parts = Parted(document);
        var asRead = new Dictionary<string, PackageTextPart>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in read) asRead.TryAdd(part.Name, part);

        var files = new List<(string Name, string Path)>();
        if (await vfs.ExistsAsync(folder, ct)) await GatherAsync(vfs, folder, string.Empty, files, ct);

        await using var write = await vfs.BeginWriteAsync(package, WriteMode.Replace, ct: ct);
        using (var zip = new ZipArchive(write.Content, ZipArchiveMode.Create, leaveOpen: true))
        {
            var written = new HashSet<string>(asRead.Keys, StringComparer.OrdinalIgnoreCase);
            var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var (name, start, end, bytes) in parts)
            {
                if (!held.Add(name)) continue;

                written.Add(name);
                var now = document.Stretch(start, end - start);
                var wasRead = asRead.TryGetValue(name, out var part) && BytesOf(part) == bytes ? part : null;

                await using var entry = zip.CreateEntry(name.TrimStart('/'), CompressionLevel.Optimal).Open();
                await Task.Run(() =>
                {
                    if (wasRead is not null) wasRead.WriteTo(entry, now, ct);
                    else PackageTextPart.Written(entry, now, PackageTextPart.EncodingOf(bytes.HasFlag(DocxPartBytes.Utf16), bytes.HasFlag(DocxPartBytes.BigEndian)),
                                                 bytes.HasFlag(DocxPartBytes.Mark), ct);
                }, ct);
            }

            foreach (var (name, path) in files.OrderBy(file => file.Name, StringComparer.Ordinal))
            {
                if (!written.Add(name)) continue;

                await using var entry = zip.CreateEntry(name.TrimStart('/'), CompressionLevel.Optimal).Open();
                await using var from = await vfs.OpenReadAsync(path, ReadIntent.Sequential, ct);
                await from.CopyToAsync(entry, ct);
            }
        }

        await write.CommitAsync(CancellationToken.None);
        return [];
    }

    /// <summary>The parts <paramref name="text"/> holds, in the order it holds them: each by its name, as its characters, and how its bytes are written.</summary>
    public static IReadOnlyList<(string Name, string Content, DocxPartBytes Bytes)> Parts(string text)
    {
        var document = ContentDocument.Of(text);

        return [.. Parted(document).Select(part => (part.Name, text[part.Start..part.End], part.Bytes))];
    }

    /// <summary>
    /// The parts <paramref name="document"/> holds, in the order it holds them: each by its name, where its characters start and end, and how
    /// its bytes are written — found by the line naming each, which opens the text and every line after a part.
    /// </summary>
    private static List<(string Name, int Start, int End, DocxPartBytes Bytes)> Parted(ContentDocument document)
    {
        const string Opening = DocxPackageText.Opening;
        var parts = new List<(string, int, int, DocxPartBytes)>();
        var line = document.Length >= Opening.Length && document.Slice(0, Opening.Length) == Opening ? 0 : document.IndexOf("\n" + Opening) is >= 0 and var first ? first + 1 : -1;

        while (line >= 0)
        {
            var close = document.IndexOf(DocxPackageText.Closing, line + Opening.Length);
            if (close < 0) break;

            var said = document.Slice(line + Opening.Length, close - line - Opening.Length).Trim();
            var space = said.IndexOf(' ');
            var (name, flags) = space < 0 ? (said, (string?)null) : (said[..space], said[(space + 1)..]);

            var start = close + DocxPackageText.Closing.Length;
            if (start < document.Length && document[start] == '\n') start++;

            var next = document.IndexOf("\n" + Opening, start);
            parts.Add((name, start, next < 0 ? document.Length : next, DocxPackageText.BytesOf(flags)));

            line = next < 0 ? -1 : next + 1;
        }

        return parts;
    }
}

/// <summary>What a package's <c>[Content_Types].xml</c> says each part is: by its name where it names it, else by its extension.</summary>
internal sealed class DocxContentTypes
{
    private readonly Dictionary<string, string> _defaults = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _overrides = new(StringComparer.OrdinalIgnoreCase);

    public static DocxContentTypes Read(string xml)
    {
        var read = new DocxContentTypes();
        var tree = DocxParser.Parse(DocxPackageText.Header("/[Content_Types].xml", DocxPartBytes.Utf8, first: true) + xml);

        foreach (var node in tree.SelfAndDescendants())
        {
            if (node.Kind != DocxKinds.Element || node.Children.Count == 0) continue;

            var tag = node.Children[0].Text;
            var name = DocxMarkup.NameOf(tag);
            var local = name[(name.IndexOf(':') + 1)..];
            var attributes = DocxMarkup.AttributesOf(tag);
            string? Attribute(string named) => attributes.FirstOrDefault(attribute => attribute.Name == named).Value;

            if (local == "Default" && Attribute("Extension") is { } extension && Attribute("ContentType") is { } type) read._defaults[extension] = type;
            else if (local == "Override" && Attribute("PartName") is { } part && Attribute("ContentType") is { } overridden) read._overrides[part] = overridden;
        }

        return read;
    }

    /// <summary>What the part named <paramref name="name"/> is, or null where nothing says.</summary>
    public string? TypeOf(string name)
    {
        if (_overrides.TryGetValue(name, out var type)) return type;

        var extension = Path.GetExtension(name).TrimStart('.');
        return _defaults.TryGetValue(extension, out var byExtension) ? byExtension : null;
    }

    /// <summary>Whether the part named <paramref name="name"/> is written in XML — what is held as text.</summary>
    public bool IsXml(string name)
    {
        if (string.Equals(name, "/[Content_Types].xml", StringComparison.OrdinalIgnoreCase)) return true;

        return TypeOf(name) is { } type && (type.EndsWith("+xml", StringComparison.OrdinalIgnoreCase) || type.EndsWith("/xml", StringComparison.OrdinalIgnoreCase));
    }
}
