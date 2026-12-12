using System.Security.Cryptography;
using System.Text;
using System.Xml;
using System.Xml.Linq;

using Nexaflow.IO.Common;

namespace Nexaflow.IO.Documents;

/// <summary>
/// OpenDocument text written either of the two ways ODF writes it, and each turned into the other whole: as a package — its styles and its
/// content two parts, its pictures and the objects it holds files beside them — or flat, one document holding all of it, its pictures and
/// objects written into it.
/// <para>
/// <strong>Package to flat.</strong> The parts' automatic styles are brought together: a style both parts write alike is written once, and a
/// name both use for different styles is given anew to the styles part's, with everything in that part naming it. Every picture the package
/// holds is written into what shows it as <c>office:binary-data</c>, every object as the document it is (a formula as its MathML), and the
/// package's meta data and settings go where a flat document keeps them.
/// </para>
/// <para>
/// <strong>Flat to package.</strong> The document is parted again: its styles, its master pages and the automatic styles they use — page
/// layouts among them — in the styles part; its scripts, its automatic styles and its body in the content part. Every picture written into it
/// is written out as a file named by what it holds, every object as a folder of its own, and the manifest names each.
/// </para>
/// <para>
/// A link to a file outside — a picture beside the document rather than in it — is relative to the document's folder in a flat document and to
/// the package in a package, so it gains or loses the step out of the package between the two.
/// </para>
/// </summary>
public static class OdtFlat
{
    /// <summary>A flat OpenDocument text's extension: the whole document as one XML file.</summary>
    public const string Extension = ".fodt";

    private const string Declaration = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>";
    private const string ManifestPart = "META-INF/manifest.xml";
    private const string MetaPart = "meta.xml";
    private const string SettingsPart = "settings.xml";
    private const string FormulaType = "application/vnd.oasis.opendocument.formula";
    private const string OleType = "application/vnd.sun.star.oleobject";

    private static readonly XNamespace Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";
    private static readonly XNamespace Style = "urn:oasis:names:tc:opendocument:xmlns:style:1.0";
    private static readonly XNamespace Text = "urn:oasis:names:tc:opendocument:xmlns:text:1.0";
    private static readonly XNamespace Table = "urn:oasis:names:tc:opendocument:xmlns:table:1.0";
    private static readonly XNamespace Draw = "urn:oasis:names:tc:opendocument:xmlns:drawing:1.0";
    private static readonly XNamespace Number = "urn:oasis:names:tc:opendocument:xmlns:datastyle:1.0";
    private static readonly XNamespace Xlink = "http://www.w3.org/1999/xlink";

    private static readonly XNamespace Form = "urn:oasis:names:tc:opendocument:xmlns:form:1.0";
    private static readonly XNamespace Manifest = "urn:oasis:names:tc:opendocument:xmlns:manifest:1.0";
    private static readonly XNamespace MathMl = "http://www.w3.org/1998/Math/MathML";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    /// <summary>Whether <paramref name="path"/> names a flat OpenDocument text.</summary>
    public static bool Names(string path) => string.Equals(Path.GetExtension(path), Extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// <paramref name="text"/> — a package's styles part and content part, as <see cref="OdtPackage"/> reads them — written as a flat document,
    /// with every file the package keeps in <paramref name="folder"/> written into it.
    /// </summary>
    public static async Task<string> FlattenAsync(IVirtualFileSystem vfs, string text, string? folder, CancellationToken ct = default)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var (styles, content, settings) = OdtPackage.Parts(text);

        if (folder is not null && await vfs.ExistsAsync(folder, ct))
        {
            var root = Path.GetFullPath(folder);
            foreach (var file in await OdtPackage.FilesAsync(vfs, root, root, ct))
                if (file is not OdtPackage.Content and not OdtPackage.Styles && !(file == OdtPackage.Settings && settings is not null))
                    files[file] = await vfs.ReadAllBytesAsync(Path.Combine(root, file.Replace('/', Path.DirectorySeparatorChar)), ct);
        }

        return Flattened(styles, content, files, settings);
    }

    /// <summary>
    /// <paramref name="text"/>, a flat document, parted as a package of <paramref name="mimeType"/>: every file but its two parts written into
    /// <paramref name="into"/> — its type, its manifest, its meta data and settings, its pictures and objects — and its parts given back, as
    /// <see cref="OdtPackage"/> reads them, for packing with them.
    /// </summary>
    /// <exception cref="InvalidDataException">The text is not a flat OpenDocument.</exception>
    public static async Task<string> UnflattenAsync(IVirtualFileSystem vfs, string text, string into, string mimeType, CancellationToken ct = default)
    {
        var (parts, files) = Unflattened(text, mimeType);
        var root = Path.GetFullPath(into);
        await vfs.CreateDirectoryAsync(root, ct);

        foreach (var (name, bytes) in files)
        {
            var path = Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar));
            await vfs.CreateDirectoryAsync(Path.GetDirectoryName(path)!, ct);
            await vfs.WriteAllBytesAsync(path, bytes, ct);
        }

        return parts;
    }

    // ── Package to flat ─────────────────────────────────────────────────────

    /// <summary>The package's parts and its other files, by their path in it, as one flat document — its settings the text's where it holds them.</summary>
    internal static string Flattened(string? styles, string content, IReadOnlyDictionary<string, byte[]> files, string? settings = null) =>
        Declaration + Document(styles, content, files, MediaTypes(files), within: "", OdtPackage.TextType, settings).ToString(SaveOptions.DisableFormatting);

    /// <summary>A document — the package's own, or an object in it, its files under <paramref name="within"/> — as one <c>office:document</c>.</summary>
    private static XElement Document(string? styles, string content, IReadOnlyDictionary<string, byte[]> files, IReadOnlyDictionary<string, string> media,
                                     string within, string mimeType, string? settingsSaid = null)
    {
        var said = Parsed(content).Root!;
        var styled = styles is { Length: > 0 } ? Parsed(styles).Root : null;
        var meta = Part(files, within + MetaPart);
        var settings = settingsSaid is { Length: > 0 } ? Lenient(settingsSaid) : Part(files, within + SettingsPart);

        var document = new XElement(Office + "document");
        foreach (var root in new[] { said, styled, meta, settings })
            if (root is not null) Declared(document, root);

        if ((said.Attribute(Office + "version") ?? styled?.Attribute(Office + "version")) is { } version) document.SetAttributeValue(Office + "version", version.Value);
        document.SetAttributeValue(Office + "mimetype", mimeType);

        var masters = styled?.Element(Office + "master-styles");
        var automatic = Automatic(styled?.Element(Office + "automatic-styles"), masters, said.Element(Office + "automatic-styles"));

        document.Add(meta?.Element(Office + "meta"),
                     settings?.Element(Office + "settings"),
                     said.Element(Office + "scripts") ?? styled?.Element(Office + "scripts"),
                     Faces(styled?.Element(Office + "font-face-decls"), said.Element(Office + "font-face-decls")),
                     styled?.Element(Office + "styles"),
                     automatic,
                     masters,
                     said.Element(Office + "body"));

        Embedded(document, files, media, within);
        return document;
    }

    /// <summary>The faces both parts declare, each once.</summary>
    private static XElement? Faces(XElement? styled, XElement? said)
    {
        if (styled is null && said is null) return null;

        var faces = new XElement(Office + "font-face-decls");
        var named = new HashSet<string>(StringComparer.Ordinal);

        foreach (var face in (said?.Elements() ?? []).Concat(styled?.Elements() ?? []))
            if (face.Attribute(Style + "name")?.Value is not { } name || named.Add(name)) faces.Add(face);

        return faces;
    }

    /// <summary>
    /// The automatic styles of both parts as one: the content part's, then the styles part's that the content part does not write alike — one
    /// whose name the content part gives a different style named anew, and everything the styles part's master pages and styles name it by with it.
    /// </summary>
    private static XElement? Automatic(XElement? styled, XElement? masters, XElement? said)
    {
        if (styled is null && said is null) return null;

        var written = new Dictionary<(string Family, string Name), XElement>();
        foreach (var style in said?.Elements() ?? [])
            if (Key(style) is { } key) written.TryAdd(key, style);

        var renamed = new Dictionary<(string Family, string Name), string>();
        var alike = new HashSet<XElement>();

        foreach (var style in styled?.Elements() ?? [])
        {
            if (Key(style) is not { } key || !written.TryGetValue(key, out var same)) continue;

            if (XNode.DeepEquals(same, style))
            {
                alike.Add(style);
                continue;
            }

            var name = key.Name;
            for (var n = 1; written.ContainsKey((key.Family, name)); n++) name = $"{key.Name}_{n}";

            renamed[key] = name;
            written[(key.Family, name)] = style;
        }

        if (renamed.Count > 0)
        {
            foreach (var style in styled!.Elements())
                if (Key(style) is { } key && renamed.TryGetValue(key, out var name)) style.SetAttributeValue(Style + "name", name);

            Renamed(styled, renamed);
            if (masters is not null) Renamed(masters, renamed);
        }

        return new XElement(Office + "automatic-styles", said?.Elements(), styled?.Elements().Where(style => !alike.Contains(style)));
    }

    /// <summary>Everything under <paramref name="scope"/> naming a style that was named anew, naming it by its new name.</summary>
    private static void Renamed(XElement scope, Dictionary<(string Family, string Name), string> renamed)
    {
        foreach (var element in scope.DescendantsAndSelf())
            foreach (var attribute in element.Attributes())
                if (Refers(element, attribute.Name) is { } family && renamed.TryGetValue((family, attribute.Value), out var name))
                    attribute.Value = name;
    }

    /// <summary>
    /// Every picture and object the document links to inside the package written into it: a picture as its bytes, an object as its own document
    /// — and a link out of the package made a link beside the document.
    /// </summary>
    private static void Embedded(XElement document, IReadOnlyDictionary<string, byte[]> files, IReadOnlyDictionary<string, string> media, string within)
    {
        foreach (var element in document.Descendants().ToList())
        {
            // A form's image control names its picture in an attribute, which holds no binary data: the picture is carried as a data URI.
            if (element.Attribute(Form + "image-data") is { } imaged && Inside(imaged.Value) is { } pictured && files.TryGetValue(within + pictured, out var picture))
                imaged.Value = $"data:{Sniffed(picture).Type};base64,{Convert.ToBase64String(picture)}";

            if (element.Attribute(Xlink + "href") is not { } href) continue;

            if (within.Length == 0 && href.Value.StartsWith("../", StringComparison.Ordinal))
            {
                href.Value = href.Value[3..];
                continue;
            }

            if (Inside(href.Value) is not { } path) continue;

            var at = within + path;
            if (element.Name == Draw + "object" || element.Name == Draw + "object-ole")
            {
                if (Embedding(files, media, at) is { } held)
                {
                    Unlinked(element);
                    element.Add(held);
                }
                else if (element.Name == Draw + "object-ole" && files.TryGetValue(at, out var ole))
                {
                    Unlinked(element);
                    element.Add(new XElement(Office + "binary-data", Convert.ToBase64String(ole)));
                }

                continue;
            }

            if (Pictured(element) && files.TryGetValue(at, out var bytes))
            {
                Unlinked(element);
                element.AddFirst(new XElement(Office + "binary-data", Convert.ToBase64String(bytes)));
            }
        }
    }

    /// <summary>The object in the package's folder <paramref name="folder"/> as it is written into a flat document, or null where it is not one.</summary>
    private static XElement? Embedding(IReadOnlyDictionary<string, byte[]> files, IReadOnlyDictionary<string, string> media, string folder)
    {
        if (!files.TryGetValue(folder + "/" + OdtPackage.Content, out var content)) return null;

        var said = Utf8.GetString(content);
        var root = Parsed(said).Root!;

        // A formula is written into a flat document as its MathML.
        if (root.Name == MathMl + "math") return root;

        var styles = files.TryGetValue(folder + "/" + OdtPackage.Styles, out var styled) ? Utf8.GetString(styled) : null;
        var type = media.GetValueOrDefault(folder + "/") ?? media.GetValueOrDefault(folder) ?? Typed(root);

        return Document(styles, said, files, media, folder + "/", type);
    }

    /// <summary>What a document is, from what its body holds, where the manifest does not say.</summary>
    private static string Typed(XElement content) =>
        content.Element(Office + "body")?.Elements().FirstOrDefault()?.Name.LocalName switch
        {
            "chart" => "application/vnd.oasis.opendocument.chart",
            "spreadsheet" => "application/vnd.oasis.opendocument.spreadsheet",
            "drawing" => "application/vnd.oasis.opendocument.graphics",
            "presentation" => "application/vnd.oasis.opendocument.presentation",
            _ => OdtPackage.TextType,
        };

    // ── Flat to package ─────────────────────────────────────────────────────

    /// <summary>The flat document's parts as a package reads them, and every other file of the package, by its path in it.</summary>
    internal static (string Text, List<(string Name, byte[] Bytes)> Files) Unflattened(string text, string mimeType)
    {
        var document = Parsed(text).Root;
        if (document?.Name != Office + "document") throw new InvalidDataException("This is not a flat OpenDocument: its root is not office:document.");

        var version = document.Attribute(Office + "version")?.Value ?? "1.2";
        var unpacking = new Unpacking();
        var (styles, content) = Parted(document, unpacking, within: "");

        List<(string Name, byte[] Bytes)> files = [("mimetype", Encoding.ASCII.GetBytes(mimeType))];
        files.AddRange(unpacking.Files);
        files.Add((ManifestPart, Manifested(unpacking.Entries, mimeType, version)));

        // Its settings are read after its content, as a package's are.
        var settings = unpacking.Files.Find(file => file.Name == SettingsPart).Bytes is { } held ? Utf8.GetString(held) : null;
        return (OdtPackage.Joined(styles, content, settings), files);
    }

    /// <summary>What unparting a flat document makes: its files, and what the manifest says of each.</summary>
    private sealed class Unpacking
    {
        public List<(string Name, byte[] Bytes)> Files { get; } = [];

        public List<(string Path, string Type)> Entries { get; } = [];

        public int Objects { get; set; }

        public void Add(string name, byte[] bytes, string type)
        {
            if (this.Files.Any(file => file.Name == name)) return;

            this.Files.Add((name, bytes));
            this.Entries.Add((name, type));
        }
    }

    /// <summary>
    /// A document — the package's own, or an object written into it, its files going under <paramref name="within"/> — parted: its pictures
    /// and objects written out, its meta data and settings made parts of their own, and its styles part and content part given back.
    /// </summary>
    private static (string Styles, string Content) Parted(XElement document, Unpacking unpacking, string within)
    {
        Written(document, unpacking, within);

        var version = document.Attribute(Office + "version")?.Value;
        var masters = document.Element(Office + "master-styles");
        var automatic = document.Element(Office + "automatic-styles");
        var faces = document.Element(Office + "font-face-decls");

        var styles = Root(document, "document-styles", version);
        styles.Add(faces, document.Element(Office + "styles"), MasterStyles(automatic, masters), masters);

        var content = Root(document, "document-content", version);
        content.Add(document.Element(Office + "scripts"), faces,
                    automatic is null ? null : new XElement(Office + "automatic-styles", automatic.Elements().Where(style => style.Name != Style + "page-layout")),
                    document.Element(Office + "body"));

        foreach (var (part, local, name) in new[] { (MetaPart, "document-meta", "meta"), (SettingsPart, "document-settings", "settings") })
        {
            if (document.Element(Office + name) is not { } held) continue;

            var root = Root(document, local, version);
            root.Add(held);
            unpacking.Add(within + part, Utf8.GetBytes(Serialized(root)), "text/xml");
        }

        unpacking.Entries.Add((within + OdtPackage.Content, "text/xml"));
        unpacking.Entries.Add((within + OdtPackage.Styles, "text/xml"));

        return (Serialized(styles), Serialized(content));
    }

    /// <summary>The automatic styles the styles part needs: its page layouts, and every one its master pages name, and what those name in turn.</summary>
    private static XElement? MasterStyles(XElement? automatic, XElement? masters)
    {
        if (automatic is null) return null;

        var styles = new Dictionary<(string Family, string Name), XElement>();
        foreach (var style in automatic.Elements())
            if (Key(style) is { } key) styles.TryAdd(key, style);

        var needed = new HashSet<XElement>();
        var waiting = new Queue<XElement>();
        if (masters is not null) waiting.Enqueue(masters);

        while (waiting.TryDequeue(out var scope))
            foreach (var element in scope.DescendantsAndSelf())
                foreach (var attribute in element.Attributes())
                    if (Refers(element, attribute.Name) is { } family && styles.TryGetValue((family, attribute.Value), out var named) && needed.Add(named))
                        waiting.Enqueue(named);

        return new XElement(Office + "automatic-styles", automatic.Elements().Where(style => style.Name == Style + "page-layout" || needed.Contains(style)));
    }

    /// <summary>
    /// Every picture and object written into the document written out into the package — a picture named by what it holds, an object a folder
    /// of its own — and what showed it linked to it; a link beside the document made a link out of the package.
    /// </summary>
    private static void Written(XElement element, Unpacking unpacking, string within)
    {
        foreach (var child in element.Elements().ToList())
        {
            // A form's image control carrying its picture as a data URI has it written out, as any picture is, and named.
            if (child.Attribute(Form + "image-data") is { Value: var data } imaged && data.StartsWith("data:", StringComparison.Ordinal) && data.IndexOf(";base64,", StringComparison.Ordinal) is > 0 and var comma)
            {
                var picture = Convert.FromBase64String(data[(comma + 8)..]);
                var (pictureExtension, pictureType) = Sniffed(picture);
                var pictureName = $"Pictures/{Convert.ToHexString(SHA256.HashData(picture))[..32]}{pictureExtension}";

                unpacking.Add(within + pictureName, picture, pictureType);
                imaged.Value = pictureName;
            }

            var isObject = child.Name == Draw + "object" || child.Name == Draw + "object-ole";

            if (isObject && child.Elements().FirstOrDefault(held => held.Name == Office + "document" || held.Name == MathMl + "math") is { } embedded)
            {
                var folder = $"Object {++unpacking.Objects}";
                var at = within + folder + "/";

                if (embedded.Name == MathMl + "math")
                {
                    unpacking.Add(at + OdtPackage.Content, Utf8.GetBytes(Declaration + embedded.ToString(SaveOptions.DisableFormatting)), "text/xml");
                    unpacking.Entries.Add((at, FormulaType));
                }
                else
                {
                    var (styles, content) = Parted(embedded, unpacking, at);
                    unpacking.Files.Add((at + OdtPackage.Styles, Utf8.GetBytes(styles)));
                    unpacking.Files.Add((at + OdtPackage.Content, Utf8.GetBytes(content)));
                    unpacking.Entries.Add((at, embedded.Attribute(Office + "mimetype")?.Value ?? Typed(embedded)));
                }

                embedded.Remove();
                Linked(child, "./" + folder);
                continue;
            }

            if ((Pictured(child) || isObject) && child.Element(Office + "binary-data") is { } binary)
            {
                var bytes = Convert.FromBase64String(string.Concat(binary.Value.Where(static c => !char.IsWhiteSpace(c))));
                string name;

                if (isObject)
                {
                    name = $"Object {++unpacking.Objects}";
                    unpacking.Add(within + name, bytes, OleType);
                }
                else
                {
                    var (extension, type) = Sniffed(bytes);
                    name = $"Pictures/{Convert.ToHexString(SHA256.HashData(bytes))[..32]}{extension}";
                    unpacking.Add(within + name, bytes, type);
                }

                binary.Remove();
                Linked(child, isObject ? "./" + name : name);
                continue;
            }

            if (within.Length == 0 && child.Attribute(Xlink + "href") is { } href && Inside(href.Value) is not null && !href.Value.StartsWith('#'))
                href.Value = "../" + href.Value;

            Written(child, unpacking, within);
        }
    }

    /// <summary>The manifest naming every file of the package and what it is.</summary>
    private static byte[] Manifested(List<(string Path, string Type)> entries, string mimeType, string version)
    {
        var manifest = new XElement(Manifest + "manifest", new XAttribute(XNamespace.Xmlns + "manifest", Manifest.NamespaceName), new XAttribute(Manifest + "version", version));
        manifest.Add(new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", "/"), new XAttribute(Manifest + "version", version),
                                  new XAttribute(Manifest + "media-type", mimeType)));

        foreach (var (path, type) in entries)
            manifest.Add(new XElement(Manifest + "file-entry", new XAttribute(Manifest + "full-path", path), new XAttribute(Manifest + "media-type", type)));

        return Utf8.GetBytes(Serialized(manifest));
    }

    /// <summary>What a picture's bytes say it is: the extension its file is given, and its media type.</summary>
    private static (string Extension, string Type) Sniffed(byte[] bytes)
    {
        ReadOnlySpan<byte> head = bytes.AsSpan(0, Math.Min(bytes.Length, 512));

        if (head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) return (".png", "image/png");
        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return (".jpg", "image/jpeg");
        if (head.StartsWith("GIF8"u8)) return (".gif", "image/gif");
        if (head.StartsWith("BM"u8)) return (".bmp", "image/bmp");
        if (head.StartsWith("II*\0"u8) || head.StartsWith("MM\0*"u8)) return (".tif", "image/tiff");
        if (head.StartsWith((ReadOnlySpan<byte>)[0xD7, 0xCD, 0xC6, 0x9A]) || (head.Length > 4 && head[0] is 1 or 2 && head[1] == 0 && head[2] == 9 && head[3] == 0)) return (".wmf", "image/x-wmf");
        if (head.Length > 44 && head[40..44].SequenceEqual(" EMF"u8)) return (".emf", "image/x-emf");
        if (head.StartsWith("VCLMTF"u8)) return (".svm", "image/x-svm");
        if (head.StartsWith("%PDF"u8)) return (".pdf", "application/pdf");
        if (head.StartsWith("%!PS"u8)) return (".eps", "image/x-eps");
        if (Encoding.UTF8.GetString(head).Contains("<svg", StringComparison.Ordinal)) return (".svg", "image/svg+xml");

        return (".bin", "application/octet-stream");
    }

    // ── Shared ──────────────────────────────────────────────────────────────

    /// <summary>A style's family and name, as what names it reaches it by — or null for what is not a style.</summary>
    private static (string Family, string Name)? Key(XElement style)
    {
        if (style.Attribute(Style + "name")?.Value is not { } name) return null;

        var family = style.Name == Style + "style" ? style.Attribute(Style + "family")?.Value
            : style.Name == Text + "list-style" ? "list"
            : style.Name == Style + "page-layout" ? "page-layout"
            : style.Name.Namespace == Number ? "data"
            : style.Name.LocalName;

        return family is null ? null : (family, name);
    }

    /// <summary>The family of the style <paramref name="attribute"/> of <paramref name="element"/> names, or null where it names none.</summary>
    private static string? Refers(XElement element, XName attribute)
    {
        if (attribute == Style + "data-style-name") return "data";
        if (attribute == Style + "page-layout-name") return "page-layout";
        if (attribute == Style + "list-style-name") return "list";
        if (attribute == Text + "cond-style-name" || attribute == Draw + "text-style-name") return "paragraph";
        if (attribute == Text + "visited-style-name") return "text";
        if (attribute == Draw + "style-name") return "graphic";
        if (attribute == Table + "default-cell-style-name") return "table-cell";

        if (attribute == Table + "style-name")
            return element.Name.LocalName switch
            {
                "table" => "table",
                "table-column" => "table-column",
                "table-row" => "table-row",
                "table-cell" or "covered-table-cell" => "table-cell",
                _ => null,
            };

        if (attribute != Text + "style-name") return null;

        if (element.Name == Text + "p" || element.Name == Text + "h") return "paragraph";
        if (element.Name == Text + "list") return "list";
        if (element.Name == Text + "section") return "section";
        if (element.Name == Text + "ruby") return "ruby";

        return element.Name.Namespace == Text ? "text" : null;
    }

    /// <summary>Whether what <paramref name="element"/> links to is a picture it shows, which a flat document holds as its bytes.</summary>
    private static bool Pictured(XElement element) =>
        element.Name == Draw + "image" || element.Name == Draw + "fill-image" || element.Name == Style + "background-image"
        || element.Name == Text + "list-level-style-image";

    /// <summary>The path inside the package a link names, or null for one to somewhere else — another site, another file, a place in the document.</summary>
    private static string? Inside(string href)
    {
        if (href.Length == 0 || href[0] is '#' or '/' || href.StartsWith("../", StringComparison.Ordinal)) return null;

        var colon = href.IndexOf(':');
        if (colon >= 0 && (href.IndexOf('/') is var slash && (slash < 0 || colon < slash))) return null;

        var path = href.StartsWith("./", StringComparison.Ordinal) ? href[2..] : href;
        return path.TrimEnd('/');
    }

    private static void Unlinked(XElement element)
    {
        foreach (var name in new[] { "href", "type", "show", "actuate" }) element.Attribute(Xlink + name)?.Remove();
    }

    private static void Linked(XElement element, string href)
    {
        element.SetAttributeValue(Xlink + "href", href);
        element.SetAttributeValue(Xlink + "type", "simple");
        element.SetAttributeValue(Xlink + "show", "embed");
        element.SetAttributeValue(Xlink + "actuate", "onLoad");
    }

    /// <summary>A part's root, under the name <paramref name="local"/>, declaring every namespace <paramref name="document"/> does.</summary>
    private static XElement Root(XElement document, string local, string? version)
    {
        var root = new XElement(Office + local);
        Declared(root, document);
        if (version is not null) root.SetAttributeValue(Office + "version", version);

        return root;
    }

    /// <summary>Every namespace <paramref name="from"/> declares declared on <paramref name="root"/> as well, where it does not use that prefix already.</summary>
    private static void Declared(XElement root, XElement from)
    {
        foreach (var declaration in from.Attributes().Where(static attribute => attribute.IsNamespaceDeclaration))
            if (root.Attribute(declaration.Name) is null) root.Add(new XAttribute(declaration.Name, declaration.Value));
    }

    /// <summary>What the manifest says each file of the package is, by its path.</summary>
    private static Dictionary<string, string> MediaTypes(IReadOnlyDictionary<string, byte[]> files)
    {
        var media = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Part(files, ManifestPart) is not { } manifest) return media;

        foreach (var entry in manifest.Elements(Manifest + "file-entry"))
            if (entry.Attribute(Manifest + "full-path")?.Value is { } path && entry.Attribute(Manifest + "media-type")?.Value is { } type)
                media[path] = type;

        return media;
    }

    /// <summary>
    /// The package's file <paramref name="name"/> — its meta data, its settings — as XML, or null where it holds none, or holds what does not read
    /// as XML: that can be carried into no flat document.
    /// </summary>
    private static XElement? Part(IReadOnlyDictionary<string, byte[]> files, string name) =>
        files.TryGetValue(name, out var bytes) ? Lenient(Utf8.GetString(bytes)) : null;

    /// <summary>The root of the XML <paramref name="xml"/> writes, or null where it does not read as XML.</summary>
    private static XElement? Lenient(string xml)
    {
        try
        {
            return Parsed(xml).Root;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    private static string Serialized(XElement root) => Declaration + root.ToString(SaveOptions.DisableFormatting);

    /// <summary>
    /// The XML <paramref name="xml"/> writes, read as far as its root element ends: a document type it declares passed over unread, as an
    /// office suite passes it, and anything a writer left after the root — which no reader takes for the document — left behind.
    /// </summary>
    private static XDocument Parsed(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')),
                                            new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreWhitespace = false });
        reader.MoveToContent();
        return new XDocument(XElement.Load(reader, LoadOptions.PreserveWhitespace));
    }
}
