using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// A section of a document and the blocks it holds — held as runs (<see cref="ContentList{T}"/>), so the section a change reaches is the section before
/// with the blocks it wrote in spliced in, every run of blocks it did not reach shared.
/// </summary>
internal sealed record DocxFlowSection(DocxSection Section, ContentList<DocxFlowBlock> Blocks);
