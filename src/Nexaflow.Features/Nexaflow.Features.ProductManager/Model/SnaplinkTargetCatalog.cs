using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;
using Nexaflow.Syntax;

namespace Nexaflow.Features.ProductManager.Model;

/// <summary>
/// A target a snaplink could legitimately point at inside a document: a markdown heading path, or a class / one of its
/// methods. Offered so a link is pointed by <em>picking</em> a real target rather than by typing a name and hoping.
/// </summary>
/// <param name="Label">What the reader sees (the heading, or the member's signature).</param>
/// <param name="Depth">Nesting level (heading level, or member-under-type), so the list reads as an outline.</param>
public sealed record TargetChoice(
    string Label,
    int Depth,
    string? Class = null,
    string? Method = null,
    IReadOnlyList<string>? TitlePath = null);

/// <summary>A link the snaplink picker offers for the file chosen in it, with the label and depth it is listed at.</summary>
public sealed record PickableLink(string Label, int Depth, Snaplink Link);

/// <summary>
/// What a document named by a snaplink offers: what it declares — the Integrity page's re-pointing list — and, for one
/// that is gone, the same-named files elsewhere under the product it probably moved to.
/// </summary>
public sealed record DocumentTargets(IReadOnlyList<TargetChoice> Targets, IReadOnlyList<string> MovedTo, string Header);

/// <summary>
/// The files under a product a snaplink can name, and what each of them offers to be pointed at. One per page: the index of
/// files by name, which a moved file is looked up in, is walked the first time it is asked for and kept.
/// </summary>
public sealed class SnaplinkTargetCatalog(string productRoot)
{
    /// <summary>How many moved-file candidates are offered.</summary>
    private const int MovedSuggestions = 8;

    private Dictionary<string, List<string>>? _filesByName;

    public string ProductRoot { get; } = productRoot;

    /// <summary>Where the file a snaplink names is, written as the file system writes it: a tab opened on it is then the same tab
    /// as one opened on the file from anywhere else.</summary>
    public string FullPath(string doc) => Path.GetFullPath(Path.IsPathRooted(doc) ? doc : Path.Combine(ProductRoot, doc));

    // ── The Integrity page: re-pointing a link ───────────────────────────────

    /// <summary>What <paramref name="doc"/> can be pointed at — or, if it is gone, where it went.</summary>
    [LocalDiskOnly("the product's repository, a checkout on this disk, which the product graph reads")]
    public DocumentTargets For(string doc)
    {
        var full = FullPath(doc);
        if (!File.Exists(full)) return Moved(doc);

        var text = SnaplinkTargets.ReadText(full);
        if (text is null) return new DocumentTargets([], [], Str.Get("ProductManager.Integrity.Targets.TooLarge"));

        var targets = new List<TargetChoice>();
        if (SnaplinkTargets.IsMarkdown(full))
        {
            foreach (var path in SnaplinkTargets.HeadingPaths(text))
                targets.Add(new TargetChoice(path[^1], path.Count - 1, TitlePath: [.. path]));
        }
        else if (SnaplinkTargets.Outline(full, text, Path.GetDirectoryName(full)) is { } outline)
        {
            foreach (var type in outline.Types)
            {
                targets.Add(new TargetChoice(type.Name, 0, Class: type.Name));
                foreach (var m in type.Members)
                    targets.Add(new TargetChoice(m.Signature, 1, Class: type.Name, Method: m.Name));
            }
            foreach (var m in outline.TopLevel)
                targets.Add(new TargetChoice(m.Signature, 0, Method: m.Name));
        }

        // Two different empties, calling for different things: a file nothing can parse can only ever take a whole-file
        // link, whereas a parsed file that declares nothing is a file to go and look at.
        var header = targets.Count > 0
            ? Str.Format("ProductManager.Integrity.Targets.CountFormat", targets.Count)
            : TreeSitterLanguages.ForFile(doc) is null
                ? Str.Format("ProductManager.Integrity.Targets.UnparsedFormat", Path.GetExtension(doc))
                : Str.Get("ProductManager.Integrity.Targets.NoneDeclared");
        return new DocumentTargets(targets, [], header);
    }

    /// <summary>A file the tree still names but that no longer exists usually just moved: the same-named files elsewhere.</summary>
    private DocumentTargets Moved(string doc)
    {
        var name = Path.GetFileName(doc);
        if (string.IsNullOrEmpty(name)) return new DocumentTargets([], [], string.Empty);

        _filesByName ??= IndexFiles();
        var moved = _filesByName.TryGetValue(name, out var matches)
            ? matches.Where(r => !string.Equals(r, doc, StringComparison.OrdinalIgnoreCase)).Take(MovedSuggestions).ToList()
            : [];

        return new DocumentTargets([], moved, moved.Count > 0
            ? Str.Format("ProductManager.Integrity.Targets.MovedFormat", name)
            : Str.Format("ProductManager.Integrity.Targets.NotFoundFormat", name));
    }

    [LocalDiskOnly("the product's repository, a checkout on this disk, which the product graph reads")]
    private Dictionary<string, List<string>> IndexFiles()
    {
        var index = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        Walk(ProductRoot);
        return index;

        void Walk(string dir)
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(dir))
                {
                    var key = Path.GetFileName(file);
                    if (!index.TryGetValue(key, out var list)) index[key] = list = [];
                    list.Add(Relative(file));
                }
                foreach (var sub in Directory.EnumerateDirectories(dir))
                    if (!IsSkipped(Path.GetFileName(sub)) && Path.GetFileName(sub) != "TestResults") Walk(sub);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* an unreadable folder offers nothing */ }
        }
    }

    // ── The snaplink picker: choosing a new link ─────────────────────────────

    /// <summary>The folders and the files a snaplink can name directly under <paramref name="dir"/>, folders first, each by name.</summary>
    [LocalDiskOnly("the product's repository, a checkout on this disk, whose files a snaplink names")]
    public IReadOnlyList<(string Name, string FullPath, bool IsFolder)> Entries(string dir)
    {
        var result = new List<(string, string, bool)>();
        try
        {
            foreach (var d in Directory.GetDirectories(dir).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                if (!IsSkipped(Path.GetFileName(d))) result.Add((Path.GetFileName(d), d, true));
            foreach (var f in Directory.GetFiles(dir).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
                if (CanBeLinked(Path.GetFileName(f))) result.Add((Path.GetFileName(f), f, false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* an unreadable folder lists nothing */ }
        return result;
    }

    /// <summary>
    /// The links a file offers: the whole file first, then its headings (markdown) or its types and their members (code).
    /// <paramref name="fullPath"/> is the file; the links name it relative to the product.
    /// </summary>
    [LocalDiskOnly("the product's repository, a checkout on this disk, whose files a snaplink names")]
    public IReadOnlyList<PickableLink> LinksIn(string fullPath)
    {
        var rel = Relative(fullPath);
        var name = Path.GetFileName(fullPath);
        var isMarkdown = IsMarkdown(name);
        var wholeFile = Str.Get("ProductManager.Picker.WholeFile");
        var links = new List<PickableLink> { new(wholeFile, 0, new Snaplink { Type = isMarkdown ? "markdown" : "code", Doc = rel }) };

        var text = SnaplinkTargets.ReadText(fullPath);
        if (text is null) return links;

        if (isMarkdown)
        {
            // SnaplinkTargets owns heading parsing, so the picker and the validator agree on what a title_path is.
            foreach (var path in SnaplinkTargets.HeadingPaths(text))
                links.Add(new PickableLink(path[^1], path.Count - 1, new Snaplink { Type = "markdown", Doc = rel, TitlePath = [.. path] }));
        }
        else if (SnaplinkTargets.Outline(fullPath, text, Path.GetDirectoryName(fullPath)) is { } outline)
        {
            foreach (var t in outline.Types)
            {
                links.Add(new PickableLink(t.Name, 0, new Snaplink { Type = "code", Doc = rel, Class = t.Name, Ast = t.AstPath }));
                foreach (var m in t.Members)
                    links.Add(new PickableLink(m.Signature, 1,
                        new Snaplink { Type = "code", Doc = rel, Class = t.Name, Method = m.Name, Ast = m.AstPath }));
            }
            foreach (var m in outline.TopLevel)
                links.Add(new PickableLink(m.Signature, 0, new Snaplink { Type = "code", Doc = rel, Method = m.Name, Ast = m.AstPath }));
        }
        return links;
    }

    /// <summary>A file's path relative to the product, with forward slashes, as a snaplink names it.</summary>
    public string Relative(string fullPath) => Path.GetRelativePath(ProductRoot, fullPath).Replace('\\', '/');

    private static bool IsSkipped(string folder) =>
        folder.StartsWith('.') || folder is "bin" or "obj" or "node_modules" or "packages";

    private static bool IsMarkdown(string name) =>
        name.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);

    private static bool CanBeLinked(string name) => IsMarkdown(name) || TreeSitterLanguages.ForEdit(name) is not null;
}
