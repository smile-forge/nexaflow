using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// An element as the markup means it (<see cref="DocxNaming"/>): which vocabulary it is from, what it is called in it, and what its
/// attributes say — standing for exactly the characters the element was written as.
///
/// <para>
/// The vocabulary is said by a short name of its own (<see cref="DocxSpaces"/>) whatever prefix the part bound it to, and the strict and
/// transitional spellings of one vocabulary are the same one, so <c>w:p</c> is a paragraph in every document.
/// </para>
/// <para>
/// The language's own node (R7): made by its first stage, read by its later stages and its builder, by nothing else.
/// </para>
/// </summary>
internal class DocxElement : ContentNode
{
    public DocxElement(ContentNode written, string space, string local, IReadOnlyList<DocxAttribute> attributes, bool ignored)
        : base(written)
    {
        Space = space;
        Local = local;
        Attributes = attributes;
        Ignored = ignored;
    }

    /// <summary>The same element, of a later stage's own type, carrying what this one says.</summary>
    protected DocxElement(DocxElement element) : base(element)
    {
        Space = element.Space;
        Local = element.Local;
        Attributes = element.Attributes;
        Ignored = element.Ignored;
    }

    /// <summary>The vocabulary it is from, by its short name (<see cref="DocxSpaces"/>) — or the vocabulary's own name where it has none.</summary>
    public string Space { get; }

    /// <summary>What it is called in its vocabulary.</summary>
    public string Local { get; }

    /// <summary>What its attributes say, in the order written.</summary>
    public IReadOnlyList<DocxAttribute> Attributes { get; }

    /// <summary>
    /// Whether a reader of the document passes it over: a branch of a choice the markup offers (<c>mc:AlternateContent</c>) that another
    /// branch was taken over, or anything inside one.
    /// </summary>
    public bool Ignored { get; }

    /// <summary>Whether it is <paramref name="local"/> in the vocabulary <paramref name="space"/>.</summary>
    public bool Is(string space, string local) => Local == local && Space == space;

    /// <summary>What the attribute <paramref name="local"/> of <paramref name="space"/> says, or null.</summary>
    public string? Attribute(string space, string local)
    {
        foreach (var attribute in Attributes)
            if (attribute.Local == local && attribute.Space == space) return attribute.Value;

        return null;
    }

    /// <summary>What the attribute <paramref name="local"/> written with no prefix says, or null.</summary>
    public string? Attribute(string local) => Attribute(string.Empty, local);

    /// <summary>Its first element child that is <paramref name="local"/> in <paramref name="space"/>, passing over what is ignored.</summary>
    public DocxElement? Child(string space, string local)
    {
        foreach (var child in Children)
            if (child is DocxElement { Ignored: false } element && element.Is(space, local)) return element;

        return null;
    }

    /// <summary>Its element children that are taken, in order.</summary>
    public IEnumerable<DocxElement> Elements()
    {
        foreach (var child in Children)
            if (child is DocxElement { Ignored: false } element) yield return element;
    }

    /// <summary>Its element children that are <paramref name="local"/> in <paramref name="space"/>, in order.</summary>
    public IEnumerable<DocxElement> Elements(string space, string local)
    {
        foreach (var child in Children)
            if (child is DocxElement { Ignored: false } element && element.Is(space, local)) yield return element;
    }

    /// <summary>What it reads as where its whole content is characters — an instruction's text, a value written as content.</summary>
    public string Content()
    {
        var text = new System.Text.StringBuilder();
        foreach (var child in Children)
        {
            if (child.Kind == DocxKinds.Text) text.Append(child.Text);
            else if (child.Kind == DocxKinds.Reference) text.Append(DocxMarkup.Decoded(child.Text));
            else if (child.Kind == DocxKinds.CData) text.Append(child.Text.AsSpan(9, Math.Max(0, child.Text.Length - 12)));
        }

        return text.ToString();
    }

    protected override ContentNode Reshaped(ContentNode shape) => new DocxElement(shape, Space, Local, Attributes, Ignored);
}

/// <summary>An attribute as the markup means it: its vocabulary's short name (empty for none), its name in it, and its value read.</summary>
internal readonly record struct DocxAttribute(string Space, string Local, string Value);

/// <summary>
/// The names elements and attributes are written with — <c>p</c>, <c>r</c>, <c>val</c> — held once each, whatever document or element
/// names one: a vocabulary has a few hundred, and a document writes them a hundred thousand times. Only so many are held, so a document
/// writing a name of its own at every turn holds its own.
/// </summary>
internal static class DocxNames
{
    private const int Most = 8192;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Held = new(StringComparer.Ordinal);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> Looked =
        Held.GetAlternateLookup<ReadOnlySpan<char>>();

    /// <summary>The one string held for <paramref name="name"/>.</summary>
    public static string Of(ReadOnlySpan<char> name)
    {
        if (Looked.TryGetValue(name, out var held)) return held;

        var made = name.ToString();
        return Held.Count < Most ? Held.GetOrAdd(made, made) : made;
    }

    /// <summary>The one string held for <paramref name="name"/>.</summary>
    public static string Of(string name) => Looked.TryGetValue(name, out var held) ? held : Held.Count < Most ? Held.GetOrAdd(name, name) : name;
}

/// <summary>
/// The vocabularies a Word document is written in, each by the short name this reader knows it by — the prefix Word writes it with —
/// whichever of its spellings, strict or transitional, a document uses.
/// </summary>
internal static class DocxSpaces
{
    public const string W = "w";
    public const string R = "r";
    public const string M = "m";
    public const string A = "a";
    public const string Wp = "wp";
    public const string Pic = "pic";
    public const string C = "c";
    public const string Dgm = "dgm";
    public const string Dsp = "dsp";
    public const string Wps = "wps";
    public const string Wpg = "wpg";
    public const string Wpc = "wpc";
    public const string Wp14 = "wp14";
    public const string W14 = "w14";
    public const string W15 = "w15";
    public const string Mc = "mc";
    public const string V = "v";
    public const string O = "o";
    public const string W10 = "w10";
    public const string Xml = "xml";
    public const string Rels = "rels";
    public const string Types = "types";
    public const string Cx = "cx";
    public const string A14 = "a14";
    public const string Xmlns = "xmlns";

    private static readonly Dictionary<string, string> Known = new(StringComparer.Ordinal)
    {
        ["http://schemas.openxmlformats.org/wordprocessingml/2006/main"] = W,
        ["http://purl.oclc.org/ooxml/wordprocessingml/main"] = W,
        ["http://schemas.openxmlformats.org/officeDocument/2006/relationships"] = R,
        ["http://purl.oclc.org/ooxml/officeDocument/relationships"] = R,
        ["http://schemas.openxmlformats.org/officeDocument/2006/math"] = M,
        ["http://purl.oclc.org/ooxml/officeDocument/math"] = M,
        ["http://schemas.openxmlformats.org/drawingml/2006/main"] = A,
        ["http://purl.oclc.org/ooxml/drawingml/main"] = A,
        ["http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"] = Wp,
        ["http://purl.oclc.org/ooxml/drawingml/wordprocessingDrawing"] = Wp,
        ["http://schemas.openxmlformats.org/drawingml/2006/picture"] = Pic,
        ["http://purl.oclc.org/ooxml/drawingml/picture"] = Pic,
        ["http://schemas.openxmlformats.org/drawingml/2006/chart"] = C,
        ["http://purl.oclc.org/ooxml/drawingml/chart"] = C,
        ["http://schemas.openxmlformats.org/drawingml/2006/diagram"] = Dgm,
        ["http://purl.oclc.org/ooxml/drawingml/diagram"] = Dgm,
        ["http://schemas.microsoft.com/office/drawing/2008/diagram"] = Dsp,
        ["http://schemas.microsoft.com/office/word/2010/wordprocessingShape"] = Wps,
        ["http://schemas.microsoft.com/office/word/2010/wordprocessingGroup"] = Wpg,
        ["http://schemas.microsoft.com/office/word/2010/wordprocessingCanvas"] = Wpc,
        ["http://schemas.microsoft.com/office/word/2010/wordprocessingDrawing"] = Wp14,
        ["http://schemas.microsoft.com/office/word/2010/wordml"] = W14,
        ["http://schemas.microsoft.com/office/word/2012/wordml"] = W15,
        ["http://schemas.openxmlformats.org/markup-compatibility/2006"] = Mc,
        ["urn:schemas-microsoft-com:vml"] = V,
        ["urn:schemas-microsoft-com:office:office"] = O,
        ["urn:schemas-microsoft-com:office:word"] = W10,
        ["http://www.w3.org/XML/1998/namespace"] = Xml,
        ["http://schemas.openxmlformats.org/package/2006/relationships"] = Rels,
        ["http://schemas.openxmlformats.org/package/2006/content-types"] = Types,
        ["http://schemas.microsoft.com/office/drawing/2014/chartex"] = Cx,
        ["http://schemas.microsoft.com/office/drawing/2010/main"] = A14,
    };

    /// <summary>The short name of the vocabulary <paramref name="uri"/> names, or the name itself where this reader does not know it.</summary>
    public static string Of(string uri) => Known.TryGetValue(uri, out var known) ? known : uri;

    /// <summary>
    /// Whether a reader of this document understands the vocabulary <paramref name="space"/> — what a choice the markup offers
    /// (<c>mc:Choice Requires</c>) is taken by.
    /// </summary>
    public static bool Understood(string space) => space is W or R or M or A or Wp or Pic or C or Dgm or Dsp or Wps or Wpg or Wpc or Wp14 or W14 or W15 or A14 or V or O;
}

/// <summary>
/// The first of a document's stages: every element as the markup means it (<see cref="DocxElement"/>) — its vocabulary found from the
/// prefixes declared round it, its attributes read — and of each choice the markup offers between ways of writing the same thing, the one
/// this reader takes, the others passed over.
///
/// <para>
/// What it made of a part, and of a block of a body, it keeps where the document keeps its stages' work (<see cref="StageMemory"/>):
/// a part or a block the parser hands back as the same object, named in the same scope, is what it was named as last time.
/// </para>
/// </summary>
internal sealed class DocxNaming(StageMemory? memory = null) : IAstStage
{
    public static DocxNaming Instance { get; } = new();

    public string Name => "docx:naming";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not BlockNode package) return tree;

        var parts = package.Children;
        ContentNode[]? named = null;

        for (var at = 0; at < parts.Count; at++)
        {
            var part = parts[at];
            if (part.Kind != DocxKinds.Part) continue;

            var made = Named(part, Scope.Root, ignored: false);
            if (ReferenceEquals(made, part)) continue;

            named ??= [.. parts];
            named[at] = made;
        }

        return named is null ? tree : package.With(named);
    }

    /// <summary>
    /// The package named, told what changed in it since the package it named last: each part the change reached followed down from what was made of
    /// the part it stands for, and every other part as it was named.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        if (memory is null || tree is not BlockNode package) return new StagedTree(this.Run(tree), null);

        return memory.Staged(typeof(DocxNaming), tree, change, this.Run, (was, made) =>
            SyntaxChange.Followed(package.Children, was.Children, made.Children, change!.Children, (_, part, before, beforeMade, within) =>
                part.Kind != DocxKinds.Part ? part
                : (within is not null && before is not null && beforeMade is not null ? this.Followed(part, before, beforeMade, within, Scope.Root, ignored: false) : null)
                  ?? this.Named(part, Scope.Root, ignored: false)) is { } parts
                ? new StagedTree(package.With(parts), change.From(made))
                : null);
    }

    /// <summary>The prefixes bound where an element stands, innermost first.</summary>
    private sealed class Scope(Scope? outer, Dictionary<string, string>? bound)
    {
        public static Scope Root { get; } = new(null, null);

        public string? Find(string prefix)
        {
            if (prefix == DocxSpaces.Xml) return DocxSpaces.Xml;

            for (var scope = this; scope is not null; scope = scope.Outer)
                if (scope.Bound?.TryGetValue(prefix, out var space) == true) return space;

            return null;
        }

        public Scope? Outer { get; } = outer;

        public Dictionary<string, string>? Bound { get; } = bound;

        /// <summary>Whether this binds every prefix <paramref name="other"/> binds, to the same vocabulary, at every depth.</summary>
        public bool Same(Scope? other)
        {
            for (Scope? one = this, two = other; ; one = one.Outer, two = two.Outer)
            {
                if (ReferenceEquals(one, two)) return true;
                if (one is null || two is null || !Alike(one.Bound, two.Bound)) return false;
            }
        }

        private static bool Alike(Dictionary<string, string>? one, Dictionary<string, string>? other) =>
            one is null ? other is null
            : other is not null && one.Count == other.Count && one.All(pair => other.TryGetValue(pair.Key, out var space) && space == pair.Value);
    }

    /// <summary>
    /// <paramref name="node"/> as the markup means it, in <paramref name="scope"/> — passed over with everything in it where
    /// <paramref name="ignored"/> — kept for a part or a block of a body, and found again for one the parser hands back as the same object.
    /// </summary>
    private ContentNode Named(ContentNode node, Scope scope, bool ignored)
    {
        if (memory is null || !(node.IsOrigin || node.Kind == DocxKinds.Part)) return this.NamedAfresh(node, scope, ignored);

        if (memory.Recalled<NamedAs>(typeof(DocxNaming), node) is { } kept && kept.Ignored == ignored && kept.Scope.Same(scope)) return kept.Made;

        var made = this.NamedAfresh(node, scope, ignored);
        memory.Keep(typeof(DocxNaming), node, new NamedAs(scope, ignored, made));
        return made;
    }

    /// <summary>What a piece was named as, and in what scope and whether passed over — which it is named as again only where both are the same.</summary>
    private sealed record NamedAs(Scope Scope, bool Ignored, ContentNode Made);

    private ContentNode NamedAfresh(ContentNode node, Scope scope, bool ignored)
    {
        if (node.IsLeaf) return node;

        if (node.Kind != DocxKinds.Element || node is DocxElement) return Rebuilt(node, scope, ignored);

        var tag = node.Children[0].Text;
        var attributes = DocxMarkup.AttributesOf(tag);

        var inner = Inside(attributes, scope);

        var (space, local) = Split(DocxMarkup.NameOf(tag), inner, element: true);

        // Held as exactly as many as it has — none, for the many elements with no attributes, held as nothing at all.
        var declared = 0;
        foreach (var (name, _) in attributes)
            if (name == "xmlns" || name.StartsWith("xmlns:", StringComparison.Ordinal)) declared++;

        var read = attributes.Count == declared ? [] : new DocxAttribute[attributes.Count - declared];
        var written = 0;
        foreach (var (name, value) in attributes)
        {
            if (name == "xmlns" || name.StartsWith("xmlns:", StringComparison.Ordinal)) continue;

            var (attributeSpace, attributeLocal) = Split(name, inner, element: false);
            read[written++] = new DocxAttribute(attributeSpace, attributeLocal, value);
        }

        var children = node.Children;
        ContentNode[]? rebuilt = null;

        // A choice between ways of writing one thing: the first branch whose vocabularies this reader understands is taken, else the
        // fallback, and every other branch passed over with everything in it.
        var choice = space == DocxSpaces.Mc && local == "AlternateContent";
        var taken = choice ? Chosen(children, inner) : -1;

        for (var at = 0; at < children.Count; at++)
        {
            var child = children[at];
            var passedOver = ignored || (choice && child.Kind == DocxKinds.Element && at != taken);
            var made = Named(child, inner, passedOver);
            if (ReferenceEquals(made, child)) continue;

            rebuilt ??= [.. children];
            rebuilt[at] = made;
        }

        var shaped = rebuilt is null ? node : node.With(rebuilt);
        return new DocxElement(shaped, space, local, read, ignored);
    }

    /// <summary>The names in scope inside an element whose start tag says <paramref name="attributes"/>, standing where <paramref name="scope"/> are.</summary>
    private static Scope Inside(IReadOnlyList<(string Name, string Value)> attributes, Scope scope)
    {
        Dictionary<string, string>? bound = null;
        foreach (var (name, value) in attributes)
        {
            if (name == "xmlns") (bound ??= [])[string.Empty] = DocxSpaces.Of(value);
            else if (name.StartsWith("xmlns:", StringComparison.Ordinal)) (bound ??= [])[name[6..]] = DocxSpaces.Of(value);
        }

        return bound is null ? scope : new Scope(scope, bound);
    }

    /// <summary>
    /// What <see cref="Named"/> makes of <paramref name="node"/>, which stands for <paramref name="was"/> changed only among what it holds as
    /// <paramref name="within"/> says, followed from <paramref name="made"/> — what was made of <paramref name="was"/> — or null where how it is named
    /// turns on what changed: its start tag, which names it and binds the names inside it, or the branches of a choice, which it takes one of.
    /// </summary>
    private ContentNode? Followed(ContentNode node, ContentNode was, ContentNode made, IReadOnlyList<ChildChange> within, Scope scope, bool ignored)
    {
        if (node.IsLeaf || made is DocxElement { Space: DocxSpaces.Mc, Local: "AlternateContent" }) return null;

        var element = node.Kind == DocxKinds.Element && node is not DocxElement;
        if (element && SyntaxChange.At(within, 0) is not null) return null;

        var tag = element ? node.Children[0].Text : null;
        var inner = tag is not null && tag.Contains("xmlns", StringComparison.Ordinal) ? Inside(DocxMarkup.AttributesOf(tag), scope) : scope;

        var children = SyntaxChange.Followed(node.Children, was.Children, made.Children, within, (_, child, before, beforeMade, inside) =>
            (inside is not null && before is not null && beforeMade is not null ? this.Followed(child, before, beforeMade, inside, inner, ignored) : null)
            ?? this.Named(child, inner, ignored));
        if (children is null) return null;

        var followed = made.With(children);
        if (memory is not null && (node.IsOrigin || node.Kind == DocxKinds.Part)) memory.Keep(typeof(DocxNaming), node, new NamedAs(scope, ignored, followed));
        return followed;
    }

    private ContentNode Rebuilt(ContentNode node, Scope scope, bool ignored)
    {
        var children = node.Children;
        ContentNode[]? rebuilt = null;

        for (var at = 0; at < children.Count; at++)
        {
            var made = Named(children[at], scope, ignored);
            if (ReferenceEquals(made, children[at])) continue;

            rebuilt ??= [.. children];
            rebuilt[at] = made;
        }

        return rebuilt is null ? node : node.With(rebuilt);
    }

    /// <summary>Which child of a choice is taken: the first <c>mc:Choice</c> whose vocabularies are all understood, else the <c>mc:Fallback</c>; -1 for none.</summary>
    private static int Chosen(IReadOnlyList<ContentNode> children, Scope scope)
    {
        var fallback = -1;
        for (var at = 0; at < children.Count; at++)
        {
            if (children[at].Kind != DocxKinds.Element) continue;

            var tag = children[at].Children[0].Text;
            var (space, local) = Split(DocxMarkup.NameOf(tag), scope, element: true);
            if (space != DocxSpaces.Mc) continue;

            if (local == "Fallback")
            {
                if (fallback < 0) fallback = at;
                continue;
            }

            if (local != "Choice") continue;

            var requires = DocxMarkup.AttributesOf(tag).FirstOrDefault(attribute => attribute.Name == "Requires").Value ?? string.Empty;
            var understood = requires.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                                     .All(prefix => scope.Find(prefix) is { } required && DocxSpaces.Understood(required));
            if (understood) return at;
        }

        return fallback;
    }

    /// <summary>A name as written split into its vocabulary — found from its prefix — and its name in it.</summary>
    private static (string Space, string Local) Split(string name, Scope scope, bool element)
    {
        var colon = name.IndexOf(':');
        if (colon < 0) return (element ? scope.Find(string.Empty) ?? string.Empty : string.Empty, DocxNames.Of(name));

        var prefix = name.AsSpan(0, colon);
        return (scope.Find(prefix.ToString()) ?? DocxNames.Of(prefix), DocxNames.Of(name.AsSpan(colon + 1)));
    }
}
