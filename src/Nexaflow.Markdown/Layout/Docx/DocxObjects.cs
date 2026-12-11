using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// What a document's builder sets on a line that is no words: the drawings, formulas, marks and fields its stages worked out, each laid by
/// what draws it — a drawing by DrawingML's painting, a formula by the maths' setting.
/// </summary>
internal sealed partial class DocxObjects(DocxTypesetting types, DocxBuilder builder, Func<ContentPart, string, double, (LayoutTree Tree, double Height)?> stories) : IDocxObjects
{
    /// <summary>What lays out the typesetting the objects are set in.</summary>
    public DocxTypesetting Types => types;

    /// <summary>The builder the objects are laid for — what finds the pictures they name.</summary>
    public DocxBuilder Builder => builder;

    public DocxInline? Inline(ContentPart part, DocxElement element, DocxRunLook? look, string inPart) => element.Space switch
    {
        DocxSpaces.M => Formula(part, element, look, inPart),
        DocxSpaces.W when element.Local is "drawing" or "pict" or "object" => Drawn(part, element, look, inPart),
        _ => null,
    };

    /// <summary>A formula — <c>m:oMath</c>, or <c>m:oMathPara</c> standing alone in its paragraph — set as Word sets it.</summary>
    private partial DocxInline? Formula(ContentPart part, DocxElement element, DocxRunLook? look, string inPart);

    /// <summary>A drawing — a picture, a shape, a group, a chart, a diagram — as DrawingML draws it.</summary>
    private partial DocxInline? Drawn(ContentPart part, DocxElement element, DocxRunLook? look, string inPart);
}
