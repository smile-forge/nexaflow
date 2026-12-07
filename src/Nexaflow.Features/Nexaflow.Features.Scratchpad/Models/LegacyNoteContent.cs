using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Nexaflow.Features.Scratchpad.Models;

/// <summary>
/// A note's words as notes kept them before they were Markdown: a flow-document section, written out as XAML. Read once, as the plain
/// text the section showed — a paragraph a line — so the note opens as its words rather than as markup, and is kept as them from then on.
/// </summary>
public static class LegacyNoteContent
{
    /// <summary>Elements whose text is layout rather than words: what sits directly inside them is the whitespace between blocks.</summary>
    private static readonly HashSet<string> Containers = new(StringComparer.Ordinal)
    {
        "Section", "List", "ListItem", "Table", "TableRowGroup", "TableRow", "TableCell", "Figure", "Floater", "BlockUIContainer",
    };

    /// <summary>True when <paramref name="content"/> is a kept flow-document section.</summary>
    public static bool IsSection(string? content) =>
        content is not null && content.TrimStart().StartsWith("<Section", StringComparison.Ordinal);

    /// <summary>The words the section showed, or null where <paramref name="content"/> is none, or cannot be read as one.</summary>
    public static string? PlainText(string? content)
    {
        if (!IsSection(content)) return null;

        try
        {
            var words = new StringBuilder();
            Write(XElement.Parse(content!, LoadOptions.PreserveWhitespace), words);
            return words.ToString().TrimEnd();
        }
        catch (XmlException) { return null; }
    }

    private static void Write(XElement element, StringBuilder words)
    {
        var holdsWords = !Containers.Contains(element.Name.LocalName);
        foreach (var node in element.Nodes())
        {
            switch (node)
            {
                case XText text when holdsWords:
                    words.Append(text.Value);
                    break;
                case XElement { Name.LocalName: "LineBreak" }:
                    words.Append('\n');
                    break;
                case XElement child:
                    Write(child, words);
                    if (child.Name.LocalName == "Paragraph") words.Append('\n');
                    break;
            }
        }
    }
}
