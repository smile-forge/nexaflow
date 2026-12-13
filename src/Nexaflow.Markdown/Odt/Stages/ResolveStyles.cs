using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// Says how everything in an OpenDocument is set, from the styles it declares (<see cref="OdtStyleSheet"/>): each paragraph's look and the
/// look of its own text, what each span, link and field sets its text in — its own style over the text round it — and how each table,
/// column, row, cell, section, frame and shape is drawn. The document's root becomes its own node carrying the style sheet, and every
/// element worked out carries what it came to (<see cref="OdtElementNode.Worked"/>), so the builder reads looks and never styles.
/// </summary>
internal sealed class ResolveStyles(StageMemory? memory = null) : IAstStage
{
    public string Name => "odt-styles";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not BlockNode root) return tree;

        var documents = root.Children.OfType<OdtElementNode>().ToList();
        var sheet = Sheet(documents);
        var walk = new Walk(sheet, Controls(root), memory);
        var parts = new ContentNode[root.Children.Count];

        for (var at = 0; at < parts.Length; at++)
        {
            var part = root.Children[at];
            parts[at] = part is OdtElementNode document ? walk.Part(document, OdtDocumentNode.PartOf(document)) : part;
        }

        return OdtDocumentNode.Of((BlockNode)root.With(parts), sheet);
    }

    /// <summary>
    /// What <paramref name="tree"/> is worked out as, told <paramref name="change"/> since the tree worked out last: what that was worked out as, but down what
    /// the change reached that holds the text's blocks, and every block it reached worked out afresh by the same sheet — or the whole worked out, where the sheet
    /// is not the one that set it, or what the change made counts its notes on otherwise than what it replaced did.
    /// </summary>
    public StagedTree Run(ContentNode tree, SyntaxChange? change) => memory is null
        ? new StagedTree(this.Run(tree), null)
        : memory.Staged(typeof(ResolveStyles), tree, change, this.Run, (was, made) =>
        {
            if (tree is not BlockNode root || made is not OdtDocumentNode before) return null;

            var sheet = this.Sheet([.. root.Children.OfType<OdtElementNode>()]);
            if (!ReferenceEquals(sheet, before.Sheet)) return null;

            var walk = new Walk(sheet, this.Controls(root), memory);
            var parts = SyntaxChange.Followed(root.Children, was.Children, made.Children, change!.Children, (_, part, stood, kept, within) =>
                part is not OdtElementNode document ? part
                : within is not null && stood is OdtElementNode read && kept is OdtElementNode worked
                    ? walk.Followed(document, read, worked, within, OdtDocumentNode.PartOf(document), 0)
                    : null);

            if (parts is null) return null;

            // What the settings say, where they are the very settings they were.
            var settings = ReferenceEquals(OdtSettings.Said(root.Children.OfType<OdtElementNode>()), OdtSettings.Said(was.Children.OfType<OdtElementNode>()))
                ? before.Settings
                : null;

            return new StagedTree(OdtDocumentNode.Of((BlockNode)root.With(parts), sheet, settings), OdtFollowing.Told(change, made));
        });

    /// <summary>
    /// The style sheet <paramref name="documents"/> set, kept while the sections it is read from — each part's font faces, styles, automatic
    /// styles and master pages — are the very sections they were: so every block styled by it is styled by the same sheet.
    /// </summary>
    private OdtStyleSheet Sheet(IReadOnlyList<OdtElementNode> documents)
    {
        var sections = new List<(object? As, ContentNode Piece)>();

        foreach (var document in documents)
            foreach (var held in document.Elements)
                if (held.Is(Office.FontFaceDecls) || held.Is(Office.Styles) || held.Is(Office.AutomaticStyles) || held.Is(Office.MasterStyles))
                    sections.Add((document.Name, held));

        if (memory is null || sections.Count == 0) return OdtStyleSheet.Of(documents);

        var basis = new OdtKeptPieces(sections);
        if (OdtKept.Recalled<OdtStyleSheet>(memory, typeof(OdtStyleSheet), sections[0].Piece, basis) is { } kept) return kept;

        var sheet = OdtStyleSheet.Of(documents);
        OdtKept.Keep(memory, typeof(OdtStyleSheet), sections[0].Piece, basis, sheet);
        return sheet;
    }

    /// <summary>
    /// The controls the document's forms declare, kept while those forms are the very elements they were — the same controls for every block,
    /// and none at all the same nothing.
    /// </summary>
    private IReadOnlyDictionary<string, OdtElementNode> Controls(BlockNode root)
    {
        var forms = new List<(object? As, ContentNode Piece)>();
        OdtFormControls.Forms(root, forms);

        if (forms.Count == 0) return NoControls;
        if (memory is null) return OdtFormControls.Of(root);

        var basis = new OdtKeptPieces(forms);
        if (OdtKept.Recalled<IReadOnlyDictionary<string, OdtElementNode>>(memory, typeof(OdtFormControls), forms[0].Piece, basis) is { } kept) return kept;

        var controls = OdtFormControls.Of(root);
        OdtKept.Keep(memory, typeof(OdtFormControls), forms[0].Piece, basis, controls);
        return controls;
    }

    /// <summary>The controls of a document with no forms.</summary>
    private static readonly IReadOnlyDictionary<string, OdtElementNode> NoControls = new Dictionary<string, OdtElementNode>();

    /// <summary>One walk of the document with its style sheet.</summary>
    private sealed class Walk(OdtStyleSheet sheet, IReadOnlyDictionary<string, OdtElementNode> controls, StageMemory? memory)
    {
        /// <summary>A part's root: its master pages' headers and footers, and its text, each read as blocks.</summary>
        public OdtElementNode Part(OdtElementNode document, OdtPart part) => Held(document, part, OdtProperties.None, inline: false);

        /// <summary>
        /// <paramref name="node"/> with every element in it worked out, its text set in <paramref name="text"/> where it is inline —
        /// written in a paragraph — and the text a paragraph of no style sets where it is not.
        /// </summary>
        private ContentNode Node(ContentNode node, OdtPart part, OdtProperties text, bool inline) =>
            node is OdtElementNode element ? Element(element, part, text, inline) : node;

        /// <summary>The character style of the link the walk is inside, or null outside every link.</summary>
        private OdtProperties? _link;

        /// <summary>
        /// <paramref name="element"/> worked out — an origin of the document kept from one reading to the next while it is the very piece it was, set
        /// by the same sheet and controls in the same text, its notes counted on from the same numbers: so the notes it counts are counted again from
        /// what it left them at.
        /// </summary>
        private OdtElementNode Element(OdtElementNode element, OdtPart part, OdtProperties text, bool inline)
        {
            if (!element.IsOrigin || memory is null || _link is not null || _cellDefaults.Count > 0) return Resolved(element, part, text, inline);

            var basis = new Styling(sheet, controls, part, text, inline, _notes[0], _notes[1]);
            if (OdtKept.Recalled<Styled>(memory, typeof(ResolveStyles), element, basis) is { } kept)
            {
                (_notes[0], _notes[1]) = (kept.Footnotes, kept.Endnotes);
                return kept.Made;
            }

            var made = Resolved(element, part, text, inline);
            OdtKept.Keep(memory, typeof(ResolveStyles), element, basis, new Styled(made, _notes[0], _notes[1]));
            return made;
        }

        /// <summary>What an origin was worked out with: the sheet and controls, its part, the text round it, and the notes counted before it.</summary>
        private sealed record Styling(OdtStyleSheet Sheet, IReadOnlyDictionary<string, OdtElementNode> Controls, OdtPart Part, OdtProperties Text, bool Inline,
                                      int Footnotes, int Endnotes);

        /// <summary>What an origin was worked out as, and the notes counted once it was.</summary>
        private sealed record Styled(OdtElementNode Made, int Footnotes, int Endnotes);

        /// <summary>
        /// <paramref name="element"/>, standing <paramref name="depth"/> deep, worked out as <paramref name="kept"/> was of <paramref name="stood"/> but where
        /// <paramref name="within"/> says what it holds changed — followed into where it holds the text's blocks and is set as nothing more than what it holds,
        /// and every piece the change made again worked out afresh: counting notes on from where what it replaced began counting them, and leaving them where
        /// that left them. Null where that cannot be said: what it replaced was never kept to say where it counted them, or what replaced it counts otherwise.
        /// </summary>
        public OdtElementNode? Followed(OdtElementNode element, OdtElementNode stood, OdtElementNode kept, IReadOnlyList<ChildChange> within, OdtPart part, int depth)
        {
            if (!Holder(element.Name) || this.Spanned(stood.Children, within) is not { } spans) return null;

            // Where the notes stand after the last piece put in by each run made again.
            var left = new NotesMet?[within.Count];

            var held = SyntaxChange.Followed(element.Children, stood.Children, kept.Children, within, (at, child, was, made, inner) =>
            {
                if (child is not OdtElementNode node) return child;

                if (inner is not null && was is OdtElementNode read && made is OdtElementNode worked && Holder(node.Name) && OdtReading.AboveBlocks(depth + 1))
                    return this.Followed(node, read, worked, inner, part, depth + 1);

                // Standing for a piece that was: counted on from where that began, leaving the notes where that left them.
                if (was is not null)
                {
                    if (this.Counted(was) is not { } counted) return null;

                    this.Met = counted.Before;
                    var again = this.Node(node, part, OdtProperties.None, inline: false);
                    return this.Met == counted.After ? again : null;
                }

                // Put in by a run made again: counted on from where what the run took away began, or from the piece put in before it.
                var run = 0;
                while (at >= within[run].At + within[run].Inserted) run++;

                this.Met = left[run] ?? spans[run].Before;
                var put = this.Node(node, part, OdtProperties.None, inline: false);
                left[run] = this.Met;
                return put;
            });

            // Each run made again leaves the notes where what it took away left them, so every piece after it counts them as it did.
            for (var run = 0; held is not null && run < within.Count; run++)
                if (within[run].Within is null && (left[run] ?? spans[run].Before) != spans[run].After) held = null;

            return held is null ? null : (OdtElementNode)SyntaxChange.Remade(element, held);
        }

        /// <summary>
        /// For each run <paramref name="within"/> makes again among <paramref name="was"/>, where the notes stood before what it took away and where that left
        /// them — read from what was kept of each piece it took away, or of the piece before it where it took none; null where any of those was not kept.
        /// </summary>
        private (NotesMet Before, NotesMet After)[]? Spanned(IReadOnlyList<ContentNode> was, IReadOnlyList<ChildChange> within)
        {
            var spans = new (NotesMet Before, NotesMet After)[within.Count];
            var grown = 0;

            for (var run = 0; run < within.Count; run++)
            {
                var change = within[run];
                var from = change.At - grown;
                grown += change.Inserted - change.Removed;
                if (change.Within is not null) continue;

                NotesMet? before = null, after = null;
                for (var at = from; at < from + change.Removed; at++)
                {
                    if (was[at] is not OdtElementNode) continue;
                    if (this.Counted(was[at]) is not { } counted) return null;

                    before ??= counted.Before;
                    after = counted.After;
                }

                if (before is null)
                {
                    var at = from - 1;
                    while (at >= 0 && was[at] is not OdtElementNode) at--;
                    if (at < 0 || this.Counted(was[at]) is not { } counted) return null;

                    before = counted.After;
                }

                spans[run] = (before.Value, after ?? before.Value);
            }

            return spans;
        }

        /// <summary>Where the notes stood before <paramref name="piece"/>, an origin worked out last time, and where working it out left them — or null where it was not kept.</summary>
        private (NotesMet Before, NotesMet After)? Counted(ContentNode piece) =>
            OdtKept.Last(memory, typeof(ResolveStyles), piece) is { Basis: Styling from, What: Styled made }
                ? (new NotesMet(from.Footnotes, from.Endnotes), new NotesMet(made.Footnotes, made.Endnotes))
                : null;

        /// <summary>How many footnotes and endnotes the walk has met.</summary>
        private NotesMet Met
        {
            get => new(_notes[0], _notes[1]);
            set => (_notes[0], _notes[1]) = (value.Footnotes, value.Endnotes);
        }

        /// <summary>How many footnotes and endnotes a walk has met.</summary>
        private readonly record struct NotesMet(int Footnotes, int Endnotes);

        /// <summary>
        /// Whether an element named <paramref name="name"/> is worked out as nothing more than what it holds, in the text round it — set by no style of its
        /// own, counting no note: every element but those worked out for what they are (<see cref="Resolved"/>).
        /// </summary>
        private static bool Holder(OdtName name) =>
            !(name == Text.P || name == Text.H || name == Text.A || name == Text.Span || name == Table.TableElement || name == Table.TableColumn
              || name == Table.TableRow || name == Table.TableCell || name == Table.CoveredTableCell || name == Text.Section || Shaped(name)
              || name == Text.Note || name == Office.Annotation || name == Text.NoteBody);

        private OdtElementNode Resolved(OdtElementNode element, OdtPart part, OdtProperties text, bool inline)
        {
            var name = element.Name;
            if (Holder(name)) return Held(element, part, text, inline);

            if (name == Text.P || name == Text.H)
            {
                var style = element[Text.CondStyleName] ?? element[Text.StyleName];
                var own = sheet.ParagraphText(style, part);
                var look = sheet.Paragraph(style, part, own);

                if (name == Text.H && int.TryParse(element[Text.OutlineLevel], out var level)) look = look with { OutlineLevel = Math.Clamp(level, 1, 10) };
                else if (name == Text.H) look = look with { OutlineLevel = look.OutlineLevel ?? 1 };
                else look = look with { OutlineLevel = null };

                return Held(element, part, own, inline: true).Working(look);
            }

            if (name == Text.A)
            {
                // A link sets what it holds in its own character style, over the text round it — and over any character style a span inside it names.
                var link = sheet.LinkText(element[Text.StyleName], part);
                var said = link.Over(text);

                var outside = _link;
                _link = link;
                var held = Held(element, part, said, inline: true);
                _link = outside;

                return held.Working(sheet.Run(said));
            }

            if (name == Text.Span)
            {
                var said = _link is { } within ? sheet.SpanInLink(element[Text.StyleName], part, text, within) : sheet.SpanText(element[Text.StyleName], part, text);
                return Held(element, part, said, inline: true).Working(sheet.Run(said));
            }

            if (name == Table.TableElement)
            {
                // A cell naming no style of its own is set in the one its column names for its cells.
                var defaults = new List<string?>();
                ColumnDefaults(element, defaults);

                _cellDefaults.Push(defaults);
                var table = Held(element, part, OdtProperties.None, inline: false);
                _cellDefaults.Pop();

                return table.Working(sheet.Table(element[Table.StyleName], part));
            }

            if (name == Table.TableColumn)
                return element.Working(sheet.Column(element[Table.StyleName], part));

            if (name == Table.TableRow)
                return Row(element, part).Working(sheet.Row(element[Table.StyleName], part));

            if (name == Table.TableCell || name == Table.CoveredTableCell)
            {
                var look = sheet.Cell(element[Table.StyleName], part);
                if (Shown(element, element[Table.StyleName], part) is { } shown) look = look with { Shown = shown };

                return Held(element, part, OdtProperties.None, inline: false).Working(look);
            }

            if (name == Text.Section)
            {
                var look = sheet.Section(element[Text.StyleName], part);
                if (element[Text.Display] == "none" || element[Text.IsHidden] == "true") look = look with { Hidden = true };

                return Held(element, part, OdtProperties.None, inline: false).Working(look);
            }

            if (Shaped(name))
            {
                // What a frame or a shape holds — a text box's paragraphs, a shape's own words — is read as blocks of its own.
                var frame = sheet.Frame(element, part);
                var words = element[Draw.TextStyleName] is { } textStyle ? sheet.Properties("paragraph", textStyle, part, Style.TextProperties) : OdtProperties.None;

                // A form's control shown on the page: what it shows, read from the forms that declare it.
                if (name == Draw.Control && element[Draw.Control] is { } id && controls.TryGetValue(id, out var control))
                    frame = frame with
                    {
                        Control = OdtFormControls.Read(control, sheet.Run(sheet.ControlText(element[Draw.TextStyleName], part)),
                                                       sheet.DataStyle(sheet.Said("graphic", element[Draw.StyleName], part, Style.DataStyleName), part)),
                    };

                return Held(element, part, words, inline: false).Working(frame);
            }

            if (name == Text.Note)
                return Held(element, part, OdtProperties.None, inline: false).Working(Note(element, part, text));

            if (name == Office.Annotation || name == Text.NoteBody)
                return Held(element, part, OdtProperties.None, inline: false);

            return Held(element, part, text, inline);
        }

        /// <summary>
        /// What a cell shows in place of its paragraphs, as a word processor reading its value shows it: the string it holds where it holds one, or
        /// its number, date or time written by its style's data style where its paragraphs say nothing.
        /// </summary>
        private string? Shown(OdtElementNode cell, string? style, OdtPart part)
        {
            if (cell[Office.StringValue] is { } said) return said;
            if (OdtValue.Of(cell) is not { } value || Says(cell)) return null;

            return OdtDataStyles.Written(value, sheet.DataStyle(sheet.Said("table-cell", style, part, Style.DataStyleName), part));
        }

        /// <summary>Whether anything within <paramref name="node"/> is written as text — read before its words are worked out, as this stage is.</summary>
        private static bool Says(ContentNode node)
        {
            foreach (var child in node.Children)
            {
                // Its elements and the text between them — not its attributes' values, which are nodes of their own too.
                if (child.IsDerived) continue;
                if (child is OdtElementNode element ? Says(element) : child.IsLeaf && child.Kind is OdtKinds.Text or OdtKinds.Reference && child.Text.Trim().Length > 0) return true;
            }

            return false;
        }

        /// <summary><paramref name="element"/> with what it holds worked out, in the same text and the same flow.</summary>
        private OdtElementNode Held(OdtElementNode element, OdtPart part, OdtProperties text, bool inline)
        {
            ContentNode[]? worked = null;

            for (var at = 0; at < element.Children.Count; at++)
            {
                var child = element.Children[at];
                if (child is not OdtElementNode) continue;

                var made = Node(child, part, text, inline);
                if (ReferenceEquals(made, child)) continue;

                worked ??= OdtChildren.Copied(element.Children);
                worked[at] = made;
            }

            return worked is null ? element : (OdtElementNode)element.With(worked);
        }

        /// <summary>The default cell style each column of the table being walked names, innermost table last.</summary>
        private readonly Stack<List<string?>> _cellDefaults = new();

        /// <summary>The most times a column written once is counted — a spreadsheet's thousand blank columns are not.</summary>
        private const int MostRepeated = 256;

        /// <summary>The default cell style each of a table's columns names, in order, a column written once counted as often as it repeats.</summary>
        private static void ColumnDefaults(OdtElementNode holder, List<string?> defaults)
        {
            foreach (var column in holder.Elements)
            {
                if (column.Is(Table.TableColumn))
                {
                    var times = Math.Clamp(int.TryParse(column[Table.NumberColumnsRepeated], out var n) ? n : 1, 1, MostRepeated);
                    for (var at = 0; at < times; at++) defaults.Add(column[Table.DefaultCellStyleName]);
                }
                else if (column.Is(Table.TableColumns) || column.Is(Table.TableHeaderColumns) || column.Is(Table.TableColumnGroup))
                {
                    ColumnDefaults(column, defaults);
                }
            }
        }

        /// <summary>A row with each cell set in its own style, or else the one its column names.</summary>
        private OdtElementNode Row(OdtElementNode row, OdtPart part)
        {
            var defaults = _cellDefaults.Count > 0 ? _cellDefaults.Peek() : [];
            var made = new ContentNode[row.Children.Count];
            var column = 0;

            for (var at = 0; at < made.Length; at++)
            {
                var child = row.Children[at];

                if (child is OdtElementNode cell && (cell.Is(Table.TableCell) || cell.Is(Table.CoveredTableCell)))
                {
                    var style = cell[Table.StyleName] ?? (column < defaults.Count ? defaults[column] : null);
                    var look = sheet.Cell(style, part);
                    if (Shown(cell, style, part) is { } shown) look = look with { Shown = shown };

                    made[at] = Held(cell, part, OdtProperties.None, inline: false).Working(look);

                    var times = Math.Clamp(int.TryParse(cell[Table.NumberColumnsRepeated], out var n) ? n : 1, 1, MostRepeated);
                    column += times;
                    continue;
                }

                made[at] = Node(child, part, OdtProperties.None, inline: false);
            }

            return (OdtElementNode)row.With(made);
        }

        /// <summary>How many footnotes, then endnotes, the walk has met.</summary>
        private readonly int[] _notes = new int[2];

        /// <summary>
        /// How a note's citation is set in the text — in the citation style the document's notes are configured with, else raised — and how its
        /// number is set leading its body.
        /// </summary>
        private OdtNoteLook Note(OdtElementNode note, OdtPart part, OdtProperties text)
        {
            var endnote = note[Text.NoteClass] == "endnote";
            var configured = endnote ? sheet.Endnotes : sheet.Footnotes;

            var citation = configured?[Text.CitationStyleName] is { } cited
                ? sheet.SpanText(cited, part, text)
                : OdtProperties.Of(new Dictionary<OdtName, string> { [Style.TextPosition] = "super 58%" }).Over(text);

            var bodyText = sheet.ParagraphText(configured?[Text.DefaultStyleName] ?? (endnote ? "Endnote" : "Footnote"), part);
            var inBody = configured?[Text.CitationBodyStyleName] is { } body ? sheet.SpanText(body, part, bodyText) : bodyText;

            // Counted through the document, footnotes and endnotes apart, from where the configuration starts them.
            var counted = ++_notes[endnote ? 1 : 0] + (int.TryParse(configured?[Text.StartValue], out var start) ? start : 0);
            var number = configured?[Style.NumPrefix] + OdtNumberFormat.Formatted(counted, configured?[Style.NumFormat] ?? "1", sync: false) + configured?[Style.NumSuffix];

            return new OdtNoteLook(sheet.Run(citation), sheet.Run(inBody), endnote, number);
        }
    }
}
