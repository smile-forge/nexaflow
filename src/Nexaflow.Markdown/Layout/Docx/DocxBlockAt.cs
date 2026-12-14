using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Where a block stands in the reading being laid: the part holding it and its place among that part's children, its own part made only when asked.
/// Kept by the block from one laying to the next, so what a page kept from a laying before put down for the block is found in the reading as it now
/// is. A block of the body stands in the body (<see cref="DocxBodyAt"/>), which is told once a laying which reading it is in: a block nothing changed
/// follows it there without being told anything, and only a block moved to another place among the body's parts is told where.
/// </summary>
internal sealed class DocxBlockAt
{
    private ContentPart? _holder;
    private DocxBodyAt? _body;
    private int _at;
    private ContentPart? _part;

    /// <summary>Says the block stands at <paramref name="at"/> among the parts of <paramref name="body"/>, in whichever reading it is in.</summary>
    public DocxBlockAt Stands(DocxBodyAt body, int at)
    {
        if (!ReferenceEquals(_body, body) || _at != at) (_holder, _body, _at, _part) = (null, body, at, null);
        return this;
    }

    /// <summary>Says the block is <paramref name="part"/>, standing where it stands in what holds it.</summary>
    public DocxBlockAt Is(ContentPart part)
    {
        (_holder, _body, _at, _part) = (part.Parent, null, part.Order, part);
        return this;
    }

    /// <summary>Says the block, standing where it was said to, is <paramref name="part"/> in the reading being laid.</summary>
    public DocxBlockAt Found(ContentPart part)
    {
        _part = part;
        return this;
    }

    /// <summary>Says the block, among the body's parts, stands <paramref name="by"/> places further along: what was written before it added as many.</summary>
    public void MovedBy(int by)
    {
        _at += by;
        _part = null;
    }

    /// <summary>Which of its holder's parts it is.</summary>
    public int Index => _at;

    /// <summary>What holds it in the reading being laid.</summary>
    private ContentPart Holder => _body is { } body ? body.Root! : _holder!;

    /// <summary>The block as the reading it now stands in reads it.</summary>
    public ContentPart Part
    {
        get
        {
            var holder = this.Holder;
            if (_part is null || !ReferenceEquals(_part.Parent, holder)) _part = holder.ChildAt(_at);
            return _part;
        }
    }

    /// <summary>Where the block begins in that reading — found without making its part.</summary>
    public int Start => _part is { } part && ReferenceEquals(part.Parent, this.Holder) ? part.Start : this.Holder.ChildSpan(_at).Start;
}

/// <summary>The body of a Word document, standing in the reading being laid — kept from one laying to the next and told each time which reading that is.</summary>
internal sealed class DocxBodyAt
{
    /// <summary>The document's top part in the reading being laid: what holds the body's blocks.</summary>
    public ContentPart? Root { get; set; }
}
