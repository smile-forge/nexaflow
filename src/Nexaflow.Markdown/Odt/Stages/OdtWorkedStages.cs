using System.Collections.Immutable;
using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Prose;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// Promotes every heading of the document's text into its outline (<see cref="ContentOutline"/>): ranked by its outline level, called by its
/// words GitHub's way, and titled by them.
/// </summary>
internal sealed class PromoteHeadings(StageMemory? memory = null) : IOutlineStage
{
    public string Name => "odt-outline";

    public ContentNode Run(ContentNode tree) => Promoted(tree);

    /// <summary>
    /// <paramref name="node"/> with every heading of the document's in it promoted into the outline — an origin of the document kept from one
    /// reading to the next while it is the very piece it was.
    /// </summary>
    private ContentNode Promoted(ContentNode node)
    {
        if (!node.IsOrigin || memory is null) return Promoting(node);

        if (OdtKept.Recalled<ContentNode>(memory, typeof(PromoteHeadings), node, null) is { } kept) return kept;

        var promoted = Promoting(node);
        OdtKept.Keep(memory, typeof(PromoteHeadings), node, null, promoted);
        return promoted;
    }

    private ContentNode Promoting(ContentNode node)
    {
        if (node is OdtElementNode heading && heading.Is(Text.H) && heading.Worked is OdtParagraphLook { OutlineLevel: { } rank })
        {
            if (OutlineMark.Of(heading) is not null) return heading;

            var title = OdtWords.Of(heading).Trim();
            var mark = new OutlineMark(rank, Called(title), title);

            return heading.With([.. heading.Children, ContentNode.Branch(Kinds.Outline, [ContentNode.Holding(Kinds.Outline, Roles.Derived, mark)], Roles.Derived)]);
        }

        // A heading inside a note, a frame or a comment is no heading of the document's.
        if (node is OdtElementNode apart && (apart.Is(Text.Note) || apart.Is(Office.Annotation) || Shaped(apart.Name))) return node;
        if (node is OdtElementNode styles && (styles.Is(Office.MasterStyles) || styles.Is(Office.Styles) || styles.Is(Office.AutomaticStyles))) return node;

        ContentNode[]? made = null;

        for (var at = 0; at < node.Children.Count; at++)
        {
            var child = node.Children[at];
            if (child.IsDerived || child.IsLeaf) continue;

            var promoted = Promoted(child);
            if (ReferenceEquals(promoted, child)) continue;

            made ??= [.. node.Children];
            made[at] = promoted;
        }

        return made is null ? node : node.With(made);
    }

    /// <summary>What a heading saying <paramref name="title"/> is called: its letters and digits lower-cased, hyphens and underscores kept, each space a hyphen.</summary>
    internal static string Called(string title)
    {
        var called = new StringBuilder(title.Length);

        foreach (var c in title)
        {
            if (char.IsLetterOrDigit(c)) called.Append(char.ToLowerInvariant(c));
            else if (c is '-' or '_') called.Append(c);
            else if (c == ' ') called.Append('-');
        }

        return called.ToString();
    }
}

/// <summary>The words an OpenDocument's paragraph draws, read from its pieces once its spaces are read (<see cref="ReadSpaces"/>).</summary>
internal static class OdtWords
{
    /// <summary>What <paramref name="node"/> draws as words: what is written as itself, each reference as its character, each drawn space and tab.</summary>
    public static string Of(ContentNode node)
    {
        var said = new StringBuilder();
        Gather(node, said);

        return said.ToString();
    }

    /// <summary>The characters <paramref name="element"/> holds as written, each reference as the character it spells — for what holds words outside any paragraph.</summary>
    public static string Characters(OdtElementNode element)
    {
        var said = new StringBuilder();

        foreach (var piece in element.Inside)
        {
            if (piece.Kind == OdtKinds.Reference) said.Append(ResolveNames.Spelled(piece));
            else if (piece.IsLeaf && piece.Kind is OdtKinds.Text or OdtKinds.Words or OdtKinds.Gap) said.Append(piece.Text);
        }

        return said.ToString().Trim();
    }

    private static void Gather(ContentNode node, StringBuilder said)
    {
        foreach (var child in node.Children)
        {
            if (child.IsDerived || child.Kind == OdtKinds.Tag) continue;

            switch (child.Kind)
            {
                case OdtKinds.Words: said.Append(child.Text); continue;
                case OdtKinds.Gap when child.Role != Roles.Silent: said.Append(' '); continue;
                case OdtKinds.Reference: said.Append(ResolveNames.Spelled(child)); continue;
                case OdtKinds.CData: said.Append(child.Text.AsSpan(9, Math.Max(0, child.Text.Length - 12))); continue;
            }

            if (child is not OdtElementNode element) continue;

            if (element.Is(Text.S)) said.Append(' ', int.TryParse(element[Text.C], out var count) ? Math.Max(count, 1) : 1);
            else if (element.Is(Text.Tab)) said.Append('\t');
            else if (element.Is(Text.LineBreak)) said.Append('\n');
            else if (element.Is(Text.Note) || element.Is(Office.Annotation) || element.Is(Text.RubyText) || Shaped(element.Name)) continue;
            else Gather(element, said);
        }
    }
}

/// <summary>
/// Finds every picture the document names — a frame's image, a picture bullet, a picture behind a page, a paragraph or a cell — where the
/// host can find it, kept on the document by the name it is named by; and reads a picture written into the document itself, as a flat
/// document writes one, from its bytes.
/// </summary>
internal sealed class FindPictures(Func<string, LayoutPicture?>? find, StageMemory? memory = null) : IAstStage
{
    public string Name => "odt-pictures";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not OdtDocumentNode document) return tree;

        var named = new HashSet<string>(StringComparer.Ordinal);
        var embedded = Gathered(document, named);

        var found = ImmutableDictionary.CreateBuilder<string, LayoutPicture>(StringComparer.Ordinal);
        if (find is not null)
            foreach (var name in named)
                if (find(name) is { } picture) found[name] = picture;

        return (embedded as OdtDocumentNode ?? document).Picturing(found.ToImmutable());
    }

    /// <summary>
    /// <paramref name="node"/> with every image written into it as its bytes read into the picture it is, and every picture it names by where it
    /// is found gathered into <paramref name="named"/> — an origin of the document kept from one reading to the next while it is the very piece it was.
    /// </summary>
    private ContentNode Gathered(ContentNode node, HashSet<string> named)
    {
        if (!node.IsOrigin || memory is null) return Gathering(node, named);

        if (OdtKept.Recalled<Pictured>(memory, typeof(FindPictures), node, null) is not { } kept)
        {
            var own = new HashSet<string>(StringComparer.Ordinal);
            kept = new Pictured(Gathering(node, own), [.. own]);
            OdtKept.Keep(memory, typeof(FindPictures), node, null, kept);
        }

        named.UnionWith(kept.Names);
        return kept.Made;
    }

    /// <summary>What a piece came to with its images read, and the pictures it names.</summary>
    private sealed record Pictured(ContentNode Made, string[] Names);

    private ContentNode Gathering(ContentNode node, HashSet<string> named)
    {
        if (node is OdtElementNode element && element[Xlink.Href] is { Length: > 0 } href
            && (element.Is(Draw.Image) || element.Is(Style.BackgroundImage) || element.Is(Text.ListLevelStyleImage) || element.Name.Local == "fill-image"))
            named.Add(href);

        if (node is OdtElementNode image && image.Is(Draw.Image) && image.Worked is null && image.Element(Office.BinaryData) is { } data)
            return Read(data) is { } picture ? image.Working(picture) : image;

        ContentNode[]? made = null;

        for (var at = 0; at < node.Children.Count; at++)
        {
            var child = node.Children[at];
            if (child.IsDerived || child.IsLeaf) continue;

            var read = Gathered(child, named);
            if (ReferenceEquals(read, child)) continue;

            made ??= [.. node.Children];
            made[at] = read;
        }

        return made is null ? node : node.With(made);
    }

    /// <summary>The picture base64 written in <paramref name="data"/> is, by what its bytes start with — or null where they are not one.</summary>
    private static EmbeddedPicture? Read(OdtElementNode data)
    {
        var written = new StringBuilder();
        foreach (var piece in data.Inside)
            if (piece.Kind == OdtKinds.Text) written.Append(piece.Text);

        byte[] bytes;
        try { bytes = Convert.FromBase64String(written.ToString()); }
        catch (FormatException) { return null; }

        return Sniffed(bytes) is { } type ? new EmbeddedPicture(type, bytes, null, null) : null;
    }

    private static string? Sniffed(byte[] bytes)
    {
        ReadOnlySpan<byte> b = bytes;

        if (b.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47 })) return "image/png";
        if (b.StartsWith(new byte[] { 0xFF, 0xD8 })) return "image/jpeg";
        if (b.StartsWith("GIF8"u8)) return "image/gif";
        if (b.StartsWith("BM"u8)) return "image/bmp";
        if (b.Length > 44 && b[40] == 0x20 && b[41] == 0x45 && b[42] == 0x4D && b[43] == 0x46) return "image/emf";
        if (b.StartsWith(new byte[] { 0xD7, 0xCD, 0xC6, 0x9A }) || b.StartsWith(new byte[] { 0x01, 0x00, 0x09, 0x00 })) return "image/wmf";

        return null;
    }
}

/// <summary>Reads the changes the document tracks — what each is, who made it and when, and what a deletion took — kept on the document by id.</summary>
internal sealed class ReadChanges : IAstStage
{
    public string Name => "odt-changes";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not OdtDocumentNode document || document.Body?.Element(Text.TrackedChanges) is not { } tracked) return tree;

        var changes = ImmutableDictionary.CreateBuilder<string, OdtChange>(StringComparer.Ordinal);

        foreach (var region in tracked.Elements)
        {
            if (!region.Is(Text.ChangedRegion) || (region[Xml.Id] ?? region[Text.Id]) is not { } id) continue;

            foreach (var change in region.Elements)
            {
                var kind = change.Is(Text.Insertion) ? OdtChangeKind.Insertion
                    : change.Is(Text.Deletion) ? OdtChangeKind.Deletion
                    : change.Is(Text.FormatChange) ? OdtChangeKind.Format
                    : (OdtChangeKind?)null;

                if (kind is null) continue;

                var info = change.Element(new OdtName(OfficeSpace, "change-info"));
                changes[id] = new OdtChange(kind.Value, info?.Element(Dc.Creator) is { } who ? OdtWords.Characters(who) : null,
                                            info?.Element(Dc.Date) is { } when ? OdtWords.Characters(when) : null,
                                            kind == OdtChangeKind.Deletion ? change : null);
                break;
            }
        }

        return document.Changing(changes.ToImmutable());
    }
}
