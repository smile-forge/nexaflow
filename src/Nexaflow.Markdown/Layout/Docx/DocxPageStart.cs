using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// What a page starts with: the section the pouring was in — the endnotes one past the last — the block of it, and the line or row of that block; what
/// the pouring carried onto the page — whether a page filling up began it, and the count of lines numbered — and whether anything was put down on it
/// at all, a page left empty by a section starting on an odd or even page starting with nothing.
/// </summary>
internal readonly record struct DocxPageStart(int Section, int Block, int Item, bool Natural, int LineNumber, bool Numbered, bool Placed)
{
    /// <summary>Where it stands in what is poured, against <paramref name="at"/>: before it, the same, after it.</summary>
    public int Against((int Section, int Block, int Item) at) =>
        this.Section != at.Section ? this.Section.CompareTo(at.Section) : this.Block != at.Block ? this.Block.CompareTo(at.Block) : this.Item.CompareTo(at.Item);
}
