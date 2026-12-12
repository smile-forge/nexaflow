using System.Collections.Frozen;

using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// An element of an OpenDocument as its stages worked it out (R7): what it is named, namespace and all, what each attribute says, and what
/// the stages after made of it — the style it is set in, the label a list gives it. Stands for exactly the characters the element it took
/// the place of did; written by the ODT stages and read by the ODT builder and edits, and nothing else.
/// </summary>
internal sealed partial class OdtElementNode : ContentNode
{
    private OdtElementNode(ContentNode written, OdtName name, FrozenDictionary<OdtName, string> attributes, object? worked, ContentNode asRead)
        : base(written)
    {
        Name = name;
        Attributes = attributes;
        Worked = worked;
        AsRead = asRead;
    }

    /// <summary>The element <paramref name="written"/> is, named as its namespaces say — <paramref name="asRead"/> the piece the parser read it as.</summary>
    public static OdtElementNode Of(ContentNode written, OdtName name, FrozenDictionary<OdtName, string> attributes, ContentNode asRead) =>
        new(written, name, attributes, null, asRead);

    /// <summary>
    /// The piece the parser read it as, before any stage worked it out — the same through every stage after, so what each made of an origin of
    /// the document is kept together, by the piece it was read as (<see cref="OdtKept"/>).
    /// </summary>
    public ContentNode AsRead { get; }

    /// <summary>What it is named: its namespace and its local name, whatever prefix the writer used.</summary>
    public OdtName Name { get; }

    /// <summary>What each of its attributes says, its references read as the characters they spell.</summary>
    public FrozenDictionary<OdtName, string> Attributes { get; }

    /// <summary>What a stage after the names worked out about it — its look, its label — or null where nothing was.</summary>
    public object? Worked { get; }

    /// <summary>What it says for <paramref name="attribute"/>, or null where it says nothing.</summary>
    public string? this[OdtName attribute] => Attributes.TryGetValue(attribute, out var value) ? value : null;

    /// <summary>Whether it is <paramref name="name"/>.</summary>
    public bool Is(OdtName name) => Name == name;

    /// <summary>The same element, with what a stage worked out about it.</summary>
    public OdtElementNode Working(object? worked) => new(this, Name, Attributes, worked, AsRead);

    /// <summary>A rewrite of it keeps what it is named, says and was worked out to be, and the piece it was read as.</summary>
    protected override ContentNode Reshaped(ContentNode shape) => new OdtElementNode(shape, Name, Attributes, Worked, AsRead);

    /// <summary>The opening tag — never anything drawn.</summary>
    public ContentNode? Opening => Children.FirstOrDefault(child => !child.IsDerived) is { Kind: OdtKinds.Tag, Role: Roles.Open } tag ? tag : null;

    /// <summary>The closing tag, where it was written.</summary>
    public ContentNode? Closing => Children.LastOrDefault(child => !child.IsDerived) is { Kind: OdtKinds.Tag, Role: Roles.Close } tag ? tag : null;

    /// <summary>Whether it is written as one tag that closes itself.</summary>
    public bool Empty => Closing is null && Opening is { } opening && opening.Children.LastOrDefault()?.Text == "/>";

    /// <summary>What it holds: everything between its tags, and nothing a stage hung on it.</summary>
    public IEnumerable<ContentNode> Inside
    {
        get
        {
            var opening = Opening;
            var closing = Closing;

            foreach (var child in Children)
                if (!child.IsDerived && !ReferenceEquals(child, opening) && !ReferenceEquals(child, closing)) yield return child;
        }
    }

    /// <summary>The elements it holds, in order.</summary>
    public IEnumerable<OdtElementNode> Elements => Inside.OfType<OdtElementNode>();

    /// <summary>The first element it holds named <paramref name="name"/>, or null.</summary>
    public OdtElementNode? Element(OdtName name) => Elements.FirstOrDefault(element => element.Name == name);

    public override string ToString() => $"<{Name}>";
}
