using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// One pouring of a document onto pages: its pages, what each starts with, and what was poured — the sections' blocks, and the endnotes' — kept from one
/// laying to the next, so the next pours again only from the page a change reaches and takes the pages after it as they were once a page starts as one of
/// them did (<see cref="DocxPaging.Pages"/>). <see cref="Read"/> is the reading it was poured for.
/// </summary>
internal sealed class DocxPoured(IReadOnlyList<DocxPage> pages, IReadOnlyList<DocxPageStart> starts, IReadOnlyList<DocxFlowSection> sections, IReadOnlyList<DocxFlowBlock> endnotes)
{
    public IReadOnlyList<DocxPage> Pages { get; } = pages;

    public IReadOnlyList<DocxPageStart> Starts { get; } = starts;

    public IReadOnlyList<DocxFlowSection> Sections { get; } = sections;

    public IReadOnlyList<DocxFlowBlock> Endnotes { get; } = endnotes;

    public ContentNode? Read { get; init; }

    /// <summary>
    /// Where the pouring stopped, short of the body's end, once its pages passed what the reader reaches: the section and the block of it poured next — or
    /// null where it poured every block.
    /// </summary>
    public (int Section, int Block)? Stopped { get; init; }
}
