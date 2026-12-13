using System.Collections.Immutable;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Prose;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// An OpenDocument as its stages worked it out (R7): its parts as written, and beside them what is true of the whole document — every style it
/// declares, every picture it names as found, every change it tracks. Written by the ODT stages and read by the ODT builder and edits alone.
/// </summary>
internal sealed class OdtDocumentNode : BlockNode
{
    private OdtDocumentNode(BlockNode written, OdtStyleSheet sheet, ImmutableDictionary<string, LayoutPicture> pictures,
                            ImmutableDictionary<string, OdtChange> changes, OdtSettings settings)
        : base(written)
    {
        Sheet = sheet;
        Pictures = pictures;
        Changes = changes;
        Settings = settings;
    }

    /// <summary>
    /// The document <paramref name="written"/> is, with the styles it declares and what its settings say — <paramref name="settings"/>, where what they say
    /// is known already.
    /// </summary>
    public static OdtDocumentNode Of(BlockNode written, OdtStyleSheet sheet, OdtSettings? settings = null) =>
        new(written, sheet, ImmutableDictionary<string, LayoutPicture>.Empty, ImmutableDictionary<string, OdtChange>.Empty,
            settings ?? OdtSettings.Of(written.Children.OfType<OdtElementNode>()));

    /// <summary>Every style the document declares.</summary>
    public OdtStyleSheet Sheet { get; }

    /// <summary>What its settings say of how it is shown.</summary>
    public OdtSettings Settings { get; }

    /// <summary>Every picture the document names that its host found, by the name it is named by.</summary>
    public ImmutableDictionary<string, LayoutPicture> Pictures { get; }

    /// <summary>Every change the document tracks, by its id.</summary>
    public ImmutableDictionary<string, OdtChange> Changes { get; }

    public OdtDocumentNode Picturing(ImmutableDictionary<string, LayoutPicture> pictures) => new(this, Sheet, pictures, Changes, Settings);

    public OdtDocumentNode Changing(ImmutableDictionary<string, OdtChange> changes) => new(this, Sheet, Pictures, changes, Settings);

    protected override BlockNode Retyped(BlockNode shape) => new OdtDocumentNode(shape, Sheet, Pictures, Changes, Settings);

    /// <summary>The roots of what was read: a package's styles, content and settings parts, or a flat document's one.</summary>
    public IEnumerable<OdtElementNode> Roots => Children.OfType<OdtElementNode>();

    /// <summary>The document's text — its <c>office:text</c>, or what stands in for it under <c>office:body</c> where a writer misnamed it — or null where it holds none.</summary>
    public OdtElementNode? Body =>
        Roots.Where(part => part.Is(Office.DocumentContent) || part.Is(Office.Document))
             .Select(part => part.Element(Office.Body) is { } body ? body.Element(Office.Text) ?? body.Elements.FirstOrDefault(held => !OtherDocument(held.Name)) : null)
             .FirstOrDefault(text => text is not null);

    /// <summary>The part <paramref name="root"/> is, by what its root element is.</summary>
    public static OdtPart PartOf(OdtElementNode root) => root.Is(Office.DocumentStyles) ? OdtPart.Styles : OdtPart.Content;
}

/// <summary>A change the document tracks: what kind it is, who made it and when, and what a deletion took away.</summary>
internal sealed record OdtChange(OdtChangeKind Kind, string? Author, string? Date, OdtElementNode? Taken);

internal enum OdtChangeKind
{
    Insertion,
    Deletion,
    Format,
}
