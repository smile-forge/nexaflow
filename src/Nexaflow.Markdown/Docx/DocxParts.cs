using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// The package a document is (Open Packaging Conventions): its parts by name, what each part's relationships lead to, and which part is
/// the document. Read from the package's own parts as they were named (<see cref="DocxNaming"/>) — the relationships of a part are the part
/// beside it under <c>_rels</c> — so nothing here is anything but the package itself, read.
/// </summary>
internal static class DocxParts
{
    /// <summary>What a relationship to the document's main part is called.</summary>
    public const string OfficeDocument = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";

    /// <summary>The same, in a document written strictly.</summary>
    public const string StrictOfficeDocument = "http://purl.oclc.org/ooxml/officeDocument/relationships/officeDocument";

    /// <summary>Where a document's main part usually is, where its package says nothing.</summary>
    public const string UsualDocument = "/word/document.xml";

    /// <summary>The name of <paramref name="part"/>, as its opening line writes it, or null for one whose line names nothing.</summary>
    public static string? NameOf(ContentNode part) =>
        part.Kind == DocxKinds.Part && part.Children.Count > 0 && part.Children[0].Part(Roles.Name) is { Kind: DocxKinds.PartName } name
            ? name.Text
            : null;

    /// <summary>The part of <paramref name="package"/> named <paramref name="name"/>, compared as the package compares names — or null.</summary>
    public static ContentNode? Find(ContentNode package, string? name)
    {
        if (name is null) return null;

        foreach (var part in package.Children)
            if (NameOf(part) is { } named && string.Equals(named, name, StringComparison.OrdinalIgnoreCase))
                return part;

        return null;
    }

    /// <summary>The elements a part holds at its top — its root element, and any written after it in error.</summary>
    public static IEnumerable<DocxElement> Elements(ContentNode part)
    {
        foreach (var child in part.Children)
            if (child is DocxElement { Ignored: false } element) yield return element;
    }

    /// <summary>The root element of <paramref name="part"/>, or null.</summary>
    public static DocxElement? Root(ContentNode? part) => part is null ? null : Elements(part).FirstOrDefault();

    /// <summary>The name of the document's main part: what the package's relationships call the office document, else where it usually is.</summary>
    public static string MainDocument(ContentNode package)
    {
        if (Root(Find(package, "/_rels/.rels")) is { } relationships)
            foreach (var relationship in relationships.Elements(DocxSpaces.Rels, "Relationship"))
                if (relationship.Attribute("Type") is OfficeDocument or StrictOfficeDocument && relationship.Attribute("Target") is { } target)
                    return Resolved("/", target);

        return UsualDocument;
    }

    /// <summary>The name of the part holding the relationships of <paramref name="part"/>: <c>/word/_rels/document.xml.rels</c>.</summary>
    public static string RelationshipsOf(string part)
    {
        var slash = part.LastIndexOf('/');
        return part[..(slash + 1)] + "_rels/" + part[(slash + 1)..] + ".rels";
    }

    /// <summary>
    /// What <paramref name="target"/>, written in a relationship of the part <paramref name="from"/>, names: another part by its name, made
    /// whole from the folder <paramref name="from"/> is in.
    /// </summary>
    public static string Resolved(string from, string target)
    {
        if (target.StartsWith('/')) return Normalised(target);

        var folder = from.EndsWith('/') ? from : from[..(from.LastIndexOf('/') + 1)];
        return Normalised(folder + target);
    }

    /// <summary>A part's name with its <c>.</c> and <c>..</c> steps walked and its escapes read.</summary>
    private static string Normalised(string name)
    {
        var steps = new List<string>();
        foreach (var step in Uri.UnescapeDataString(name).Split('/'))
        {
            if (step.Length == 0 || step == ".") continue;
            if (step == "..")
            {
                if (steps.Count > 0) steps.RemoveAt(steps.Count - 1);
                continue;
            }

            steps.Add(step);
        }

        return "/" + string.Join('/', steps);
    }

    /// <summary>The name of the part <paramref name="piece"/> stands in, found from the parts holding it — or null for one in none.</summary>
    public static string? Holding(Ast.ContentPart piece)
    {
        for (var up = piece; up is not null; up = up.Parent)
            if (NameOf(up.Node) is { } name) return name;

        return null;
    }

    /// <summary>The part of <paramref name="root"/> named <paramref name="name"/> — found among the nodes, and only it made a part of the reading — or null.</summary>
    public static Ast.ContentPart? Named(Ast.ContentPart root, string? name)
    {
        if (name is null) return null;

        var parts = root.Node.Children;
        for (var at = 0; at < parts.Count; at++)
            if (NameOf(parts[at]) is { } named && string.Equals(named, name, StringComparison.OrdinalIgnoreCase))
                return root.ChildAt(at);

        return null;
    }
}

/// <summary>One relationship of a part: what it is called in the part, what kind of thing it leads to, and where.</summary>
/// <param name="Id">What the part names it by: <c>rId5</c>.</param>
/// <param name="Type">What kind of relationship it is, by the name its type is given.</param>
/// <param name="Target">The part it leads to, by its name — or, for one leading out of the package, the address as written.</param>
/// <param name="External">Whether it leads out of the package.</param>
internal sealed record DocxRelationship(string Id, string Type, string Target, bool External)
{
    /// <summary>The last word of its type: <c>image</c>, <c>hyperlink</c>, <c>header</c>.</summary>
    public string Kind => Type[(Type.LastIndexOf('/') + 1)..];
}

/// <summary>The relationships of one part, by the id the part names each by.</summary>
internal sealed class DocxRelationships
{
    private readonly Dictionary<string, DocxRelationship> _byId = new(StringComparer.Ordinal);

    /// <summary>The relationships of the part <paramref name="part"/> in <paramref name="package"/> — none where it has none.</summary>
    public static DocxRelationships Of(ContentNode package, string part)
    {
        var read = new DocxRelationships();
        if (DocxParts.Root(DocxParts.Find(package, DocxParts.RelationshipsOf(part))) is not { } root) return read;

        foreach (var relationship in root.Elements(DocxSpaces.Rels, "Relationship"))
        {
            if (relationship.Attribute("Id") is not { } id || relationship.Attribute("Target") is not { } target) continue;

            var external = string.Equals(relationship.Attribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase);
            read._byId[id] = new DocxRelationship(id, relationship.Attribute("Type") ?? string.Empty,
                external ? target : DocxParts.Resolved(part, target), external);
        }

        return read;
    }

    /// <summary>The relationship the part names <paramref name="id"/>, or null.</summary>
    public DocxRelationship? this[string? id] => id is not null && _byId.TryGetValue(id, out var relationship) ? relationship : null;

    /// <summary>Every relationship, in no order.</summary>
    public IEnumerable<DocxRelationship> All => _byId.Values;
}
