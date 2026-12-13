using System.Runtime.CompilerServices;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// A document's notes as its pages put them down: each footnote laid at the width of the column its mark stands in, the separator Word draws
/// above them, and the endnotes, which follow the document's text as paragraphs of their own.
/// </summary>
internal sealed class DocxNotesLaying(ContentPart root, DocxFacts facts, DocxBlockLaying laying, Func<ContentPart, DocxBlockAt>? where = null)
{
    private readonly Dictionary<(string Id, double Width), (LayoutTree Tree, double Height)?> _laid = [];

    /// <summary>The note of <paramref name="kind"/> — <c>footnote</c>, <c>endnote</c> — numbered <paramref name="id"/>, in its part, or null.</summary>
    private (ContentPart? Note, string Part) Note(string kind, string id)
    {
        var name = facts.Related(kind == "footnote" ? "footnotes" : "endnotes");
        if (DocxParts.Named(root, name) is not { } part) return (null, name ?? string.Empty);

        foreach (var story in part.Children)
            if (story.Node is DocxElement { Space: DocxSpaces.W } holder && holder.Local == kind + "s")
                foreach (var note in story.Children)
                    if (note.Node is DocxElement { Space: DocxSpaces.W } element && element.Local == kind && element.Attribute(DocxSpaces.W, "id") == id)
                        return (note, name!);

        return (null, name!);
    }

    /// <summary>The footnote <paramref name="id"/> laid <paramref name="width"/> wide, or null where there is none.</summary>
    public (LayoutTree Tree, double Height)? Footnote(string id, double width)
    {
        if (_laid.TryGetValue((id, width), out var known)) return known;

        var (note, part) = Note("footnote", id);
        return _laid[(id, width)] = note is null ? null : laying.Stacked(note, part, width, null);
    }

    /// <summary>The separator above a page's footnotes, as the document writes it — its footnote of that type — laid <paramref name="width"/> wide.</summary>
    public (LayoutTree Tree, double Height)? Separator(double width) =>
        Separating("footnote") is ({ } note, var part) ? laying.Stacked(note, part, width, null) : null;

    /// <summary>Where the footnote <paramref name="id"/> — none, the separator above a page's footnotes — stands in the reading, or null: found once for each.</summary>
    public (int Start, int End)? Span(string? id)
    {
        var key = id ?? string.Empty;
        if (_spans.TryGetValue(key, out var known)) return known;

        var note = id is null ? Separating("footnote").Note : Note("footnote", id).Note;
        return _spans[key] = note is null ? null : (note.Start, note.End);
    }

    /// <summary>Where each footnote asked after stands, by its id — the separator by none.</summary>
    private readonly Dictionary<string, (int Start, int End)?> _spans = new(StringComparer.Ordinal);

    /// <summary>
    /// The note of <paramref name="kind"/> — <c>footnote</c>, <c>endnote</c> — the document writes as the separator drawn above its notes of
    /// that kind, in its part, or null.
    /// </summary>
    private (ContentPart? Note, string Part) Separating(string kind)
    {
        var name = facts.Related(kind + "s");
        if (DocxParts.Named(root, name) is not { } part) return (null, name ?? string.Empty);

        foreach (var note in part.SelfAndDescendants())
            if (note.Node is DocxElement { Space: DocxSpaces.W } element && element.Local == kind && element.Attribute(DocxSpaces.W, "type") == "separator")
                return (note, name!);

        return (null, name!);
    }

    /// <summary>
    /// The endnotes the body refers to, in the order it refers to them, each paragraph of them a block laid <paramref name="width"/> wide — after
    /// the separator the document draws above them, where it refers to any.
    /// </summary>
    public List<DocxFlowBlock> Endnotes(ContentPart body, double width)
    {
        var blocks = new List<DocxFlowBlock>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // The marks are found among the nodes: only which notes, in what order, is asked — nothing of where any stands.
        var marks = new List<string>();
        Endnoted(body.Node, marks, top: true);
        foreach (var id in marks)
        {
            if (!seen.Add(id)) continue;

            var (note, name) = Note("endnote", id);
            if (note is null) continue;

            if (blocks.Count == 0 && Separating("endnote") is ({ } separator, var separatorPart))
                Laid(separator, separatorPart, width, blocks);
            Laid(note, name, width, blocks);
        }

        return blocks;
    }

    /// <summary>The endnotes each block refers to, kept with the block: a node never changes, so what it refers to is found once.</summary>
    private static readonly ConditionalWeakTable<ContentNode, string[]> EndnotesHeld = new();

    /// <summary>
    /// The endnotes <paramref name="node"/> refers to, in order, onto <paramref name="into"/> — each block counted from where it starts found
    /// once and kept, so a body is read again only where it changed.
    /// </summary>
    private static void Endnoted(ContentNode node, List<string> into, bool top)
    {
        if (!top && node.IsOrigin)
        {
            into.AddRange(EndnotesHeld.GetValue(node, static block =>
            {
                var own = new List<string>();
                Endnoted(block, own, top: true);
                return [.. own];
            }));
            return;
        }

        if (node is DocxNoteMark { Endnote: true, InNote: false } mark) into.Add(mark.Id);
        foreach (var child in node.Children) Endnoted(child, into, top: false);
    }

    /// <summary>
    /// Each paragraph of <paramref name="note"/>, in <paramref name="part"/>, laid <paramref name="width"/> wide onto <paramref name="blocks"/> — each standing
    /// where <paramref name="where"/> keeps it, so a page kept from a pouring before finds it as the reading now has it.
    /// </summary>
    private void Laid(ContentPart note, string part, double width, List<DocxFlowBlock> blocks)
    {
        foreach (var paragraph in note.Children)
        {
            var at = where?.Invoke(paragraph) ?? new DocxBlockAt().Is(paragraph);

            // A table is laid as its rows, which the paging puts down one by one.
            if (paragraph.Node is DocxTable table)
            {
                var rows = laying.TableLaid(paragraph, table, part, width, null);
                blocks.Add(new DocxFlowBlock(at, table, paragraph, null, rows.Height) { Table = rows });
            }
            else if (laying.Lay(paragraph, part, width) is { } laid) blocks.Add(new DocxFlowBlock(at, paragraph.Node, paragraph, laid.Tree, laid.Height));
        }
    }
}
