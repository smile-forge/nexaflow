using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// Every heading of a document's body promoted into its outline: each paragraph its style or its own properties give an outline level
/// (Word's headings are level one to nine; body text has none) marked with its rank, what its words call it, and those words — so the
/// Writing page lists them, and a deep link finds them.
/// </summary>
internal sealed class DocxOutline : IOutlineStage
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
            if (!inBody || block is not DocxParagraph { Look.OutlineLevel: >= 0 and <= 8 } paragraph || OutlineMark.Of(block) is not null) continue;

            var said = new StringBuilder();
            DocxWords.Said(paragraph, said);
            var title = string.Join(' ', said.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (title.Length == 0) continue;

            made ??= [.. blocks];
            made[at] = block.Holding(Kinds.Outline, Roles.Derived, new OutlineMark(paragraph.Look.OutlineLevel!.Value + 1, Called(title), title));
        }

        return made is null ? tree : document.With(made);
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
