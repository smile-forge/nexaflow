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
internal sealed class DocxNotes(StageMemory? memory = null) : IAstStage
{
    public static DocxNotes Instance { get; } = new();

    public string Name => "docx:notes";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not DocxDocument document) return tree;

        if (this.Numbered(document) is not { } numbered) return tree;

        var parts = document.Children;
        ContentNode[]? made = null;
        for (var at = 0; at < parts.Count; at++)
        {
            var part = parts[at];
            var marked = DocxKeeping.Part(memory, typeof(DocxNotes), part, numbered.Numbers, () => this.Marking(part, numbered.Drawn));
            if (ReferenceEquals(marked, parts[at])) continue;

            made ??= [.. parts];
            made[at] = marked;
        }

        var result = made is null ? tree : document.With(made);
        memory?.Keep(typeof(NotesDrawn), result, numbered);
        return result;
    }

    /// <summary>
    /// The document with every note mark drawn, told what changed in it since the document marked last: each part the change reached followed down
    /// to the blocks it reached, and every other as it was marked — while every block the change reached refers to the very notes it did, so every
    /// note is numbered as it was.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change)
    {
        if (memory is null || tree is not DocxDocument document) return new StagedTree(this.Run(tree), null);

        return memory.Staged(typeof(DocxNotes), tree, change, this.Run, (was, made) =>
        {
            if (was is not DocxDocument before || !ReferenceEquals(before.Facts, document.Facts) || !this.ReferAlike(document, was, change!.Children)) return null;
            if (memory.Recalled<NotesDrawn>(typeof(NotesDrawn), made) is not { } numbered) return ReferenceEquals(made, was) ? new StagedTree(tree, change.From(made)) : null;

            var parts = SyntaxChange.Followed(document.Children, was.Children, made.Children, change.Children, (_, part, stood, _, within) =>
                DocxKeeping.Followed(memory, typeof(DocxNotes), part, stood, within, numbered.Numbers,
                    marked => AstRewrite.Each(part, stood!, marked, within!, node => Marked(node, numbered.Drawn), block => this.RecalledMarks(block, numbered.Drawn),
                                              (block, made) => this.KeepMarks(block, made, numbered.Drawn)),
                    () => this.Marking(part, numbered.Drawn)));
            if (parts is null) return null;

            var now = document.With(parts);
            memory.Keep(typeof(NotesDrawn), now, numbered);
            return new StagedTree(now, change.From(made));
        });
    }

    /// <summary>What every note the body refers to is drawn as — numbered in the order it refers to them — or null where it refers to none.</summary>
    private NotesDrawn? Numbered(DocxDocument document)
    {
        var settings = document.Facts.Settings;
        var drawn = new Dictionary<(bool Endnote, string Id), string>();
        var counted = (Footnote: settings.FootnoteStart, Endnote: settings.EndnoteStart);

        // Numbered in the order the body refers to them.
        var referred = new List<(bool Endnote, string Id, bool Custom)>();
        if (DocxParts.Find(document, document.Facts.Main) is { } main) this.ReferencesIn(main, referred);

        foreach (var (endnote, id, custom) in referred)
        {
            if (drawn.ContainsKey((endnote, id))) continue;

            if (custom)
            {
                drawn[(endnote, id)] = string.Empty;
                continue;
            }

            var number = endnote ? counted.Endnote++ : counted.Footnote++;
            drawn[(endnote, id)] = DocxNumbering.Written(number, endnote ? settings.EndnoteFormat : settings.FootnoteFormat);
        }

        if (drawn.Count == 0) return null;

        // What every note is drawn as: a part whose marks were drawn from the same is what it was.
        return new NotesDrawn(drawn, DocxKeptEntries.Of(drawn.Select(pair => new KeyValuePair<string, object?>($"{pair.Key.Item1}|{pair.Key.Item2}", pair.Value))));
    }

    /// <summary><paramref name="part"/> with every note mark in it drawn as <paramref name="drawn"/> says, each block kept with what its marks were drawn as.</summary>
    private ContentNode Marking(ContentNode part, Dictionary<(bool, string), string> drawn) =>
        AstRewrite.Each(part, node => Marked(node, drawn), block => this.RecalledMarks(block, drawn), (block, made) => this.KeepMarks(block, made, drawn));

    /// <summary>What every note is drawn as, and the same said so it can be held against what a part was marked from.</summary>
    private sealed record NotesDrawn(Dictionary<(bool, string), string> Drawn, DocxKeptEntries Numbers);

    /// <summary>
    /// Whether what <paramref name="node"/> holds — standing for <paramref name="was"/> changed as <paramref name="changes"/> says — refers to the very
    /// notes, in order, that what <paramref name="was"/> held did: found following the change down to what it made again, each block on the way
    /// keeping what it refers to as the block it stands for did.
    /// </summary>
    private bool ReferAlike(ContentNode node, ContentNode was, IReadOnlyList<ChildChange> changes)
    {
        var grown = 0;
        foreach (var change in changes)
        {
            var stood = change.At - grown;
            grown += change.Inserted - change.Removed;

            // Characters written between tags refer to no note.
            if (change.Kind is DocxChange.Characters) continue;

            if (change.Within is null)
            {
                var now = new List<(bool Endnote, string Id, bool Custom)>();
                var then = new List<(bool Endnote, string Id, bool Custom)>();
                for (var at = change.At; at < change.At + change.Inserted; at++) this.ReferencesIn(node.Children[at], now);
                for (var at = stood; at < stood + change.Removed; at++) this.ReferencesIn(was.Children[at], then);
                if (!now.SequenceEqual(then)) return false;
                continue;
            }

            var child = node.Children[change.At];
            var before = was.Children[stood];
            if (!this.ReferAlike(child, before, change.Within)) return false;

            if (child.IsOrigin && memory?.Recalled<NotesReferred>(typeof(NotesReferred), before) is { } referred) memory.Keep(typeof(NotesReferred), child, referred);
        }

        return true;
    }

    /// <summary>
    /// Every note <paramref name="node"/> refers to, in order — whether an endnote, its id, and whether its writer chose its mark — onto
    /// <paramref name="into"/>, read once for each block of a body while it is the same block.
    /// </summary>
    private void ReferencesIn(ContentNode node, List<(bool Endnote, string Id, bool Custom)> into)
    {
        if (node.IsOrigin && memory is not null)
        {
            into.AddRange(this.ReferencesOf(node));
            return;
        }

        if (node is DocxRun)
        {
            into.AddRange(Referred(node));
            return;
        }

        foreach (var child in node.Children) this.ReferencesIn(child, into);
    }

    /// <summary>
    /// The notes <paramref name="block"/> refers to, in order — found once and kept with it, and from the blocks inside it counted from where
    /// they start (a paragraph in a table's cell) as each of those was kept, so a long table is read again only where it changed.
    /// </summary>
    private IReadOnlyList<(bool Endnote, string Id, bool Custom)> ReferencesOf(ContentNode block)
    {
        if (memory!.Recalled<NotesReferred>(typeof(NotesReferred), block) is not { } referred)
        {
            var found = new List<(bool Endnote, string Id, bool Custom)>();
            if (block is DocxRun) found.AddRange(Referred(block));
            else foreach (var child in block.Children) this.ReferencesIn(child, found);

            memory.Keep(typeof(NotesReferred), block, referred = new NotesReferred(found));
        }

        return referred.References;
    }

    /// <summary>Every note the runs of <paramref name="node"/> refer to, in order, read now.</summary>
    private static IEnumerable<(bool Endnote, string Id, bool Custom)> Referred(ContentNode node)
    {
        foreach (var piece in node.SelfAndDescendants())
        {
            if (piece is not DocxRun run) continue;

            foreach (var reference in run.Elements())
            {
                if (reference.Space != DocxSpaces.W || reference.Local is not ("footnoteReference" or "endnoteReference")) continue;

                yield return (reference.Local == "endnoteReference", reference.Attribute(DocxSpaces.W, "id") ?? string.Empty,
                              reference.Attribute(DocxSpaces.W, "customMarkFollows") is "1" or "true" or "on");
            }
        }
    }

    /// <summary>The notes a block refers to, in order, as read once for it.</summary>
    private sealed record NotesReferred(IReadOnlyList<(bool Endnote, string Id, bool Custom)> References);

    /// <summary>
    /// <paramref name="block"/> with every note mark in it drawn, kept for the same block while every note it refers to is drawn as it was —
    /// asked of what is drawn where it stands — or null, the block to be marked now.
    /// </summary>
    private ContentNode? RecalledMarks(ContentNode block, Dictionary<(bool, string), string> drawn) =>
        memory?.Recalled<MarkedAs>(typeof(DocxNotes), block) is { } kept && Alike(kept.Said, this.ReferencesOf(block), drawn) ? kept.Made : null;

    /// <summary>Keeps <paramref name="block"/> with its note marks drawn, and what each note it refers to was drawn as.</summary>
    private void KeepMarks(ContentNode block, ContentNode made, Dictionary<(bool, string), string> drawn)
    {
        if (memory is null) return;

        var references = this.ReferencesOf(block);
        var said = new string?[references.Count];
        for (var at = 0; at < said.Length; at++) said[at] = drawn.GetValueOrDefault((references[at].Endnote, references[at].Id));

        memory.Keep(typeof(DocxNotes), block, new MarkedAs(said, made));
    }

    /// <summary>Whether each note <paramref name="references"/> names is drawn as <paramref name="said"/> says it was.</summary>
    private static bool Alike(string?[] said, IReadOnlyList<(bool Endnote, string Id, bool Custom)> references, Dictionary<(bool, string), string> drawn)
    {
        if (said.Length != references.Count) return false;

        for (var at = 0; at < said.Length; at++)
            if (!string.Equals(said[at], drawn.GetValueOrDefault((references[at].Endnote, references[at].Id)), StringComparison.Ordinal)) return false;

        return true;
    }

    /// <summary>A block with its note marks drawn, and what each note it refers to was drawn as.</summary>
    private sealed record MarkedAs(string?[] Said, ContentNode Made);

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
