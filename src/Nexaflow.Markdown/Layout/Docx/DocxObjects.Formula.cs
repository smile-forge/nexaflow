using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

internal sealed partial class DocxObjects
{
    /// <summary>What sets the document's formulas, made when the first is laid.</summary>
    private DocxMathSetter? _maths;

    private partial DocxInline? Formula(ContentPart part, DocxElement element, DocxRunLook? look, string inPart) =>
        element is DocxMathNode { Ignored: false } formula ? (_maths ??= new DocxMathSetter(Types)).Set(part, formula, look) : null;
}
