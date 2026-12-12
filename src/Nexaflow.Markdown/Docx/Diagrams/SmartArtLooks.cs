using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Docx.Diagrams;

/// <summary>
/// A diagram's quick style (21.4.5 <c>dgm:styleDef</c>): for each style label, which of the theme's line, fill, effect and font styles a shape
/// taking it is drawn in.
/// </summary>
internal sealed class SmartArtQuickStyle
{
    private readonly Dictionary<string, DrawingStyleRefs> _labels = new(StringComparer.Ordinal);

    /// <summary>The quick style of a diagram naming none: it knows no label, so every shape is drawn as one whose label a quick style does not name.</summary>
    public static SmartArtQuickStyle Usual { get; } = new();

    /// <summary>The style refs the label <paramref name="label"/> names, or null for a label it does not know.</summary>
    public DrawingStyleRefs? Of(string? label) => label is not null && _labels.TryGetValue(label, out var style) ? style : null;

    /// <summary>The quick style <paramref name="definition"/> (<c>dgm:styleDef</c>) writes.</summary>
    public static SmartArtQuickStyle Of(DocxElement definition)
    {
        var read = new SmartArtQuickStyle();
        foreach (var label in definition.Elements(DocxSpaces.Dgm, "styleLbl"))
            if (label.Attribute("name") is { } name && DrawingStyleRefs.Of(label.Child(DocxSpaces.Dgm, "style")) is { } style)
                read._labels.TryAdd(name, style);

        return read;
    }
}

/// <summary>
/// A list of colours a style label gives its shapes one of each (21.4.4 <c>dgm:fillClrLst</c> and its peers): the colours, and how a shape's
/// place among those taking the label picks its colour — the list repeated (<c>repeat</c>), spread across them (<c>span</c>) or gone round
/// (<c>cycle</c>), the way round the hues they turn (<c>cw</c>, <c>ccw</c>).
/// </summary>
internal sealed record SmartArtColorList(string Method, string HueDirection, IReadOnlyList<DrawingColor> Colors)
{
    public static SmartArtColorList Empty { get; } = new("span", "cw", []);

    public static SmartArtColorList Of(DocxElement? list)
    {
        if (list is null) return Empty;

        var colors = new List<DrawingColor>();
        foreach (var written in list.Elements())
            if (written.Space == DocxSpaces.A && DrawingColor.In(Holding(written)) is { } color) colors.Add(color);

        return new SmartArtColorList(list.Attribute("meth") ?? "span", list.Attribute("hueDir") ?? "cw", colors);
    }

    /// <summary>An element holding only <paramref name="color"/>, for reading it as the colour it is.</summary>
    private static DocxElement Holding(DocxElement color) => new(ContentNode.Branch(DocxKinds.Element, [color]), DocxSpaces.A, "color", [], false);

    public bool Equals(SmartArtColorList? other) =>
        other is not null && Method == other.Method && HueDirection == other.HueDirection && Colors.SequenceEqual(other.Colors);

    public override int GetHashCode() => HashCode.Combine(Method, Colors.Count);
}

/// <summary>What a style label's colours are (21.4.4 <c>dgm:styleLbl</c> of a colour definition): its shapes' fills, lines and effects, and its text's.</summary>
internal sealed record SmartArtColorLabel(SmartArtColorList Fill, SmartArtColorList Line, SmartArtColorList Effect, SmartArtColorList TextLine,
                                          SmartArtColorList TextFill, SmartArtColorList TextEffect)
{
    public static SmartArtColorLabel Of(DocxElement label) => new(
        SmartArtColorList.Of(label.Child(DocxSpaces.Dgm, "fillClrLst")),
        SmartArtColorList.Of(label.Child(DocxSpaces.Dgm, "linClrLst")),
        SmartArtColorList.Of(label.Child(DocxSpaces.Dgm, "effectClrLst")),
        SmartArtColorList.Of(label.Child(DocxSpaces.Dgm, "txLinClrLst")),
        SmartArtColorList.Of(label.Child(DocxSpaces.Dgm, "txFillClrLst")),
        SmartArtColorList.Of(label.Child(DocxSpaces.Dgm, "txEffectClrLst")));
}

/// <summary>A diagram's colour definition (21.4.4 <c>dgm:colorsDef</c>): what colours each style label gives the shapes taking it.</summary>
internal sealed class SmartArtColors
{
    private readonly Dictionary<string, SmartArtColorLabel> _labels = new(StringComparer.Ordinal);

    /// <summary>The colours of a diagram naming none: every label's lists empty, so the quick style's own colours stand.</summary>
    public static SmartArtColors Usual { get; } = new();

    /// <summary>The colours the label <paramref name="label"/> gives, or null for a label it does not know.</summary>
    public SmartArtColorLabel? Of(string? label) => label is not null && _labels.TryGetValue(label, out var colors) ? colors : null;

    /// <summary>The colour definition <paramref name="definition"/> (<c>dgm:colorsDef</c>) writes.</summary>
    public static SmartArtColors Of(DocxElement definition)
    {
        var read = new SmartArtColors();
        foreach (var label in definition.Elements(DocxSpaces.Dgm, "styleLbl"))
            if (label.Attribute("name") is { } name) read._labels.TryAdd(name, SmartArtColorLabel.Of(label));

        return read;
    }
}
