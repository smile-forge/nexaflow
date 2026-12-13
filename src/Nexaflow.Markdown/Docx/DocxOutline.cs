using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// Every heading of a document's body promoted into its outline: each paragraph its style or its own properties give an outline level
/// (Word's headings are level one to nine; body text has none) marked with its rank, what its words call it, and those words — so the
/// Writing page lists them, and a deep link finds them.
/// </summary>
internal sealed class DocxOutline(StageMemory? memory = null) : IOutlineStage
{
    public static DocxOutline Instance { get; } = new();

    public string Name => "docx:outline";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not DocxDocument document) return tree;

        var blocks = document.Children;
        ContentNode[]? made = null;
        var inBody = false;

        for (var at = 0; at < blocks.Count; at++)
        {
            var block = blocks[at];
            if (block is DocxBodyHead) { inBody = true; continue; }
            if (block is DocxBodyTail) break;
            if (!inBody) continue;

            var outlined = Outlined(block);
            if (ReferenceEquals(outlined, block)) continue;

            made ??= [.. blocks];
            made[at] = outlined;
        }

        return made is null ? tree : document.With(made);
    }

    /// <summary>
    /// The document with its headings promoted, told what changed in it since the document promoted last: each block of the body the change reached
    /// promoted again, and every other as it was.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        if (memory is null || tree is not DocxDocument document) return new StagedTree(this.Run(tree), null);

        return memory.Staged(typeof(DocxOutline), tree, change, this.Run, (was, made) =>
        {
            var (head, tail) = (-1, document.Children.Count);
            for (var at = 0; at < document.Children.Count; at++)
            {
                if (document.Children[at] is DocxBodyHead) head = at;
                else if (document.Children[at] is DocxBodyTail) { tail = at; break; }
            }

            return SyntaxChange.Followed(document.Children, was.Children, made.Children, change!.Children, (at, block, _, _, _) =>
                head >= 0 && at > head && at < tail ? Outlined(block) : block) is { } blocks
                ? new StagedTree(SyntaxChange.Remade(document, blocks), change.From(made))
                : null;
        });
    }

    /// <summary><paramref name="block"/> promoted into the outline where it is a heading — a paragraph with a level saying words — else as it is.</summary>
    private static ContentNode Outlined(ContentNode block)
    {
        if (block is not DocxParagraph { Look.OutlineLevel: >= 0 and <= 8 } paragraph || OutlineMark.Of(block) is not null) return block;

        var said = new StringBuilder();
        DocxWords.Said(paragraph, said);
        var title = string.Join(' ', said.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        return title.Length == 0 ? block : block.Holding(Kinds.Outline, Roles.Derived, new OutlineMark(paragraph.Look.OutlineLevel!.Value + 1, Called(title), title));
    }

    /// <summary>What a heading's words call it: its letters and digits lower-cased, its spaces hyphens — or <c>section</c> where that is nothing.</summary>
    private static string Called(string title)
    {
        var called = new StringBuilder(title.Length);
        foreach (var character in title)
            if (char.IsLetterOrDigit(character) || character is '-' or '_') called.Append(char.ToLowerInvariant(character));
            else if (character == ' ') called.Append('-');

        return called.Length > 0 ? called.ToString() : "section";
    }
}
