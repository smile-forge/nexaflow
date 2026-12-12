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

namespace Nexaflow.IO.Documents.Docx;

/// <summary>
/// A Word document (<c>.docx</c>) as the text the <c>docx</c> language reads (<see cref="DocxParser"/>), and back: every part of the package
/// written in XML held in the text, each behind the line naming it, and every other part — a picture, an embedded workbook, a font — laid
/// out in a folder of its own, where the document finds it by its name. The text is the only truth for what it holds, and the folder for
/// what it holds: packing writes each from where it is.
/// <para>
/// A package is a zip to the file system, so it is reached the way any archive is — in a folder, in a zip, on a location — and read and
/// written back through it.
/// </para>
/// </summary>
public static class DocxPackage
{
    /// <summary>A Word document's extension.</summary>
    public const string Extension = ".docx";

    /// <summary>The extensions of what Word writes as such a package: a document, one with macros, and their templates.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".docx", ".docm", ".dotx", ".dotm"];

    private const string ContentTypes = "/[Content_Types].xml";

    /// <summary>Whether <paramref name="path"/> names a Word package.</summary>
    public static bool Names(string path) => Extensions.Any(extension => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Lays the package at <paramref name="package"/> — wherever <paramref name="vfs"/> reaches it — out in <paramref name="folder"/>, every
    /// part not written in XML at its name under it, and gives the text of every part that is. An entry that would land outside the folder is
    /// not written.
    /// </summary>
    /// <exception cref="InvalidDataException">It is no package: it says nothing of what its parts are.</exception>
    public static async Task<string> UnpackAsync(IVirtualFileSystem vfs, string package, string folder, CancellationToken ct = default)
    {
        var root = Path.GetFullPath(folder);
        await vfs.CreateDirectoryAsync(root, ct);

        var entries = new List<(string Name, byte[] Bytes)>();
        try
        {
            using var zip = new ZipArchive(new MemoryStream(await vfs.ReadAllBytesAsync(package, ct), writable: false), ZipArchiveMode.Read);
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/')) continue;

                await using var read = entry.Open();
                using var whole = new MemoryStream();
                await read.CopyToAsync(whole, ct);
                entries.Add(("/" + entry.FullName.Replace('\\', '/').TrimStart('/'), whole.ToArray()));
            }
        }
        catch (InvalidDataException error)
        {
            throw new InvalidDataException($"{Path.GetFileName(package)} is not a Word document: {error.Message}", error);
        }

        var types = entries.FirstOrDefault(entry => string.Equals(entry.Name, ContentTypes, StringComparison.OrdinalIgnoreCase));
        if (types.Bytes is null) throw new InvalidDataException($"{Path.GetFileName(package)} is not a Word document: it says nothing of what its parts are.");

        var kinds = DocxContentTypes.Read(Decoded(types.Bytes, out _));

        var parts = new List<(string Name, string Text, DocxPartBytes Bytes)>();
        foreach (var (name, bytes) in entries)
        {
            if (kinds.IsXml(name))
            {
                var text = Decoded(bytes, out var written);
                if (text.Contains("\n" + DocxPackageText.Opening, StringComparison.Ordinal))
                    throw new InvalidDataException($"The part {name} holds the line a Word document's parts are named by, and cannot be held as text.");

                parts.Add((name, text, written));
                continue;
            }

            var target = Path.GetFullPath(Path.Combine(root, name.TrimStart('/')));
            if (!target.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;

            await vfs.CreateDirectoryAsync(Path.GetDirectoryName(target)!, ct);
            await vfs.WriteAllBytesAsync(target, bytes, ct);
        }

        var held = new StringBuilder();
        foreach (var (name, text, written) in parts.OrderBy(part => Rank(part.Name, kinds)).ThenBy(part => part.Name, StringComparer.Ordinal))
        {
            held.Append(DocxPackageText.Header(name, written, first: held.Length == 0));
            held.Append(text);
        }

        return held.ToString();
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

    /// <summary>The characters <paramref name="bytes"/> say, in the encoding their mark or their declaration names, and how they were written.</summary>
    private static string Decoded(byte[] bytes, out DocxPartBytes written)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            written = DocxPartBytes.Mark;
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            written = DocxPartBytes.Utf16 | DocxPartBytes.Mark;
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            written = DocxPartBytes.Utf16 | DocxPartBytes.BigEndian | DocxPartBytes.Mark;
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }

        if (bytes.Length >= 2 && bytes[0] == '<' && bytes[1] == 0)
        {
            written = DocxPartBytes.Utf16;
            return Encoding.Unicode.GetString(bytes);
        }

        if (bytes.Length >= 2 && bytes[0] == 0 && bytes[1] == '<')
        {
            written = DocxPartBytes.Utf16 | DocxPartBytes.BigEndian;
            return Encoding.BigEndianUnicode.GetString(bytes);
        }

        written = DocxPartBytes.Utf8;
        return Encoding.UTF8.GetString(bytes);
    }

    /// <summary><paramref name="text"/> as the bytes <paramref name="written"/> says the part was written in.</summary>
    private static byte[] Encoded(string text, DocxPartBytes written)
    {
        Encoding encoding = written.HasFlag(DocxPartBytes.Utf16)
            ? new UnicodeEncoding(bigEndian: written.HasFlag(DocxPartBytes.BigEndian), byteOrderMark: false)
            : new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        var body = encoding.GetBytes(text);
        if (!written.HasFlag(DocxPartBytes.Mark)) return body;

        byte[] mark = written.HasFlag(DocxPartBytes.Utf16)
            ? written.HasFlag(DocxPartBytes.BigEndian) ? [0xFE, 0xFF] : [0xFF, 0xFE]
            : [0xEF, 0xBB, 0xBF];

        return [.. mark, .. body];
    }

    /// <summary>
    /// Writes <paramref name="text"/> — the parts of a document written in XML — and every file under <paramref name="folder"/> as the
    /// package <paramref name="package"/>, put in place whole, so a save that fails leaves it as it was. Both ends go through
    /// <paramref name="vfs"/>; the package is built in memory first. Nothing a document held as text names is ever missing.
    /// </summary>
    /// <exception cref="NotSupportedException">Where the package is cannot be written — inside a disc image.</exception>
    public static async Task<IReadOnlyList<string>> PackAsync(IVirtualFileSystem vfs, string text, string folder, string package, CancellationToken ct = default)
    {
        var parts = Parts(text);

        var files = new List<(string Name, string Path)>();
        if (await vfs.ExistsAsync(folder, ct)) await GatherAsync(vfs, folder, string.Empty, files, ct);

        var entries = new List<(string Name, byte[] Bytes)>(parts.Count + files.Count);
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (name, content, bytes) in parts)
            if (written.Add(name)) entries.Add((name.TrimStart('/'), Encoded(content, bytes)));

        foreach (var (name, path) in files.OrderBy(file => file.Name, StringComparer.Ordinal))
            if (written.Add(name)) entries.Add((name.TrimStart('/'), await vfs.ReadAllBytesAsync(path, ct)));

        using var packed = new MemoryStream();
        using (var zip = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, bytes) in entries)
            {
                await using var write = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
                await write.WriteAsync(bytes, ct);
            }

        await vfs.ReplaceAsync(package, packed.ToArray(), ct);
        return [];
    }

    /// <summary>The parts <paramref name="text"/> holds, in the order it holds them: each by its name, as its characters, and how its bytes are written.</summary>
    public static IReadOnlyList<(string Name, string Content, DocxPartBytes Bytes)> Parts(string text)
    {
        var parts = new List<(string, string, DocxPartBytes)>();
        foreach (var part in DocxParser.Parse(text).Children)
        {
            if (part.Kind != DocxKinds.Part || part.Children.Count == 0) continue;

            var header = part.Children[0];
            if (header.Part(Roles.Name) is not { Kind: DocxKinds.PartName } name) continue;

            var content = new StringBuilder();
            for (var at = 1; at < part.Children.Count; at++) content.Append(part.Children[at].Print());

            parts.Add((name.Text, content.ToString(), DocxPackageText.BytesOf(header.Part(Roles.Trivia) is { Kind: DocxKinds.PartFlags } flags ? flags.Text : null)));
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
