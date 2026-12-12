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
        DocxSpaces.W when element is DocxNoteMark mark => Marked(part, mark, look),
        DocxSpaces.W when element.Local is "separator" or "continuationSeparator" => Separator(part, element.Local == "separator", look),
        _ => null,
    };

    /// <summary>A formula — <c>m:oMath</c>, or <c>m:oMathPara</c> standing alone in its paragraph — set as Word sets it.</summary>
    private partial DocxInline? Formula(ContentPart part, DocxElement element, DocxRunLook? look, string inPart);

    /// <summary>A drawing — a picture, a shape, a group, a chart, a diagram — as DrawingML draws it.</summary>
    private partial DocxInline? Drawn(ContentPart part, DocxElement element, DocxRunLook? look, string inPart);

    /// <summary>A note's mark, drawn as its number — or the mark its writer chose — every character of it standing for the whole mark.</summary>
    private static DocxInline? Marked(ContentPart part, DocxNoteMark mark, DocxRunLook? look)
    {
        if (mark.Drawn.Length == 0) return null;

        return new DocxWordsInline(part, look ?? new DocxRunLook(), mark.Drawn,
            [.. Enumerable.Repeat(0, mark.Drawn.Length)], [.. Enumerable.Repeat(part.Length, mark.Drawn.Length)]);
    }

    /// <summary>
    /// The rule parting the notes from the text above them: two inches of a hairline, or, where notes go on from the page before, the width of
    /// the column — as Word draws its separators.
    /// </summary>
    private DocxInline Separator(ContentPart part, bool first, DocxRunLook? look)
    {
        var width = DocxUnits.Dip(first ? 144 : 432);
        var ink = types.Ink(0xFF000000);
        return new DocxObjectInline(part, look ?? new DocxRunLook(), width, DocxUnits.Dip(6), (build, at) =>
        {
            var piece = build.Open(DocxPieceKinds.Drawing, part, at, LayoutStops.Both);
            build.Draw(new RuleMark(new LayoutRect(0, DocxUnits.Dip(3), width, 0.75), ink));
            build.Covers(new LayoutRect(0, 0, width, DocxUnits.Dip(6)));
            build.Close();
            return piece;
        });
    }
}
