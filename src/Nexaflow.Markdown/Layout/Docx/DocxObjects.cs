using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// What a document's builder sets on a line that is no words: the drawings, formulas, marks and fields its stages worked out, each laid by
/// what draws it.
/// </summary>
internal sealed class DocxObjects(DocxTypesetting types, DocxBuilder builder) : IDocxObjects
{
    public DocxInline? Inline(ContentPart part, DocxElement element, DocxRunLook? look, string inPart) => null;
}
