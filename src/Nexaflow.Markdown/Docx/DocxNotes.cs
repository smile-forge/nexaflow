using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// A note's mark (<c>w:footnoteReference</c>, <c>w:endnoteReference</c> in the text; <c>w:footnoteRef</c>, <c>w:endnoteRef</c> opening the
/// note itself): which note it is, whether a footnote or an endnote, and what it is drawn as — its number in the format the document's
/// settings give, or the mark its writer chose.
/// </summary>
internal sealed class DocxNoteMark : DocxElement, IDocxWorkedOut
{
    public DocxNoteMark(DocxElement element, bool endnote, string id, string drawn, bool inNote) : base(element)
    {
        Endnote = endnote;
        Id = id;
        Drawn = drawn;
        InNote = inNote;
    }

    public bool Endnote { get; }

    /// <summary>The id of the note it marks, as its part numbers it.</summary>
    public string Id { get; }

    /// <summary>What it is drawn as.</summary>
    public string Drawn { get; }

    /// <summary>Whether it opens the note itself, rather than standing in the text the note is about.</summary>
    public bool InNote { get; }

    public object WorkedOut => (Endnote, Id, Drawn, InNote);

    protected override ContentNode Reshaped(ContentNode shape) =>
        new DocxNoteMark(new DocxElement(shape, Space, Local, Attributes, Ignored), Endnote, Id, Drawn, InNote);
}

/// <summary>
/// The marks of a document's notes numbered as Word numbers them (17.11): each footnote and endnote referred to in the body counted in the
/// order its reference is written, from where the settings start them, in the format they give — a reference whose writer chose its own mark
/// (<c>w:customMarkFollows</c>) drawn as the characters after it and not counted — and each note's own opening mark the same as its reference.
/// </summary>
internal sealed class DocxNotes : IAstStage
{
    public static DocxNotes Instance { get; } = new();

    public string Name => "docx:notes";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not DocxDocument document) return tree;

        var settings = document.Facts.Settings;
        var drawn = new Dictionary<(bool Endnote, string Id), string>();
        var counted = (Footnote: settings.FootnoteStart, Endnote: settings.EndnoteStart);

        // Numbered in the order the body refers to them.
        var main = DocxParts.Find(document, document.Facts.Main);
        foreach (var node in main?.SelfAndDescendants() ?? [])
        {
            if (node is not DocxRun run) continue;

            foreach (var reference in run.Elements())
            {
                if (reference.Space != DocxSpaces.W || reference.Local is not ("footnoteReference" or "endnoteReference")) continue;

                var endnote = reference.Local == "endnoteReference";
                var id = reference.Attribute(DocxSpaces.W, "id") ?? string.Empty;
                if (drawn.ContainsKey((endnote, id))) continue;

                if (reference.Attribute(DocxSpaces.W, "customMarkFollows") is "1" or "true" or "on")
                {
                    drawn[(endnote, id)] = string.Empty;
                    continue;
                }

                var number = endnote ? counted.Endnote++ : counted.Footnote++;
                drawn[(endnote, id)] = DocxNumbering.Written(number, endnote ? settings.EndnoteFormat : settings.FootnoteFormat);
            }
        }

        if (drawn.Count == 0) return tree;

        var parts = document.Children;
        ContentNode[]? made = null;
        for (var at = 0; at < parts.Count; at++)
        {
            var marked = AstRewrite.Each(parts[at], node => Marked(node, drawn));
            if (ReferenceEquals(marked, parts[at])) continue;

            made ??= [.. parts];
            made[at] = marked;
        }

        return made is null ? tree : document.With(made);
    }

    private static ContentNode Marked(ContentNode node, Dictionary<(bool, string), string> drawn)
    {
        if (node is not DocxElement { Space: DocxSpaces.W, Ignored: false } element || element is DocxNoteMark) return node;

        switch (element.Local)
        {
            case "footnoteReference" or "endnoteReference":
                var endnote = element.Local == "endnoteReference";
                var id = element.Attribute(DocxSpaces.W, "id") ?? string.Empty;
                return drawn.TryGetValue((endnote, id), out var said) ? new DocxNoteMark(element, endnote, id, said, inNote: false) : node;

            // A note's own mark says what its reference says: the note it opens is found from the note holding it.
            case "footnote" or "endnote":
                var noteId = element.Attribute(DocxSpaces.W, "id") ?? string.Empty;
                var isEndnote = element.Local == "endnote";
                if (!drawn.TryGetValue((isEndnote, noteId), out var mark)) return node;

                return AstRewrite.Each(node, inner => inner is DocxElement { Space: DocxSpaces.W, Local: "footnoteRef" or "endnoteRef" } opening and not DocxNoteMark
                    ? new DocxNoteMark(opening, isEndnote, noteId, mark, inNote: true)
                    : inner);

            default:
                return node;
        }
    }
}
