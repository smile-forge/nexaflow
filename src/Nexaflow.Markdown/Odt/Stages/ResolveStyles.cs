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
internal sealed class ResolveStyles : IAstStage
{
    public string Name => "odt-styles";

    public ContentNode Run(ContentNode tree)
    {
        if (tree is not BlockNode root) return tree;

        var sheet = OdtStyleSheet.Of(root.Children.OfType<OdtElementNode>());
        var walk = new Walk(sheet, OdtFormControls.Of(root));
        var parts = new ContentNode[root.Children.Count];

        for (var at = 0; at < parts.Length; at++)
        {
            var part = root.Children[at];
            parts[at] = part is OdtElementNode document ? walk.Part(document, OdtDocumentNode.PartOf(document)) : part;
        }

        return OdtDocumentNode.Of((BlockNode)root.With(parts), sheet);
    }

    /// <summary>One walk of the document with its style sheet.</summary>
    private sealed class Walk(OdtStyleSheet sheet, IReadOnlyDictionary<string, OdtElementNode> controls)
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

        private OdtElementNode Element(OdtElementNode element, OdtPart part, OdtProperties text, bool inline)
        {
            var name = element.Name;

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
                return Held(element, part, OdtProperties.None, inline: false).Working(sheet.Cell(element[Table.StyleName], part));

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
                    frame = frame with { Control = OdtFormControls.Read(control, sheet.Run(words)) };

                return Held(element, part, words, inline: false).Working(frame);
            }

            if (name == Text.Note)
                return Held(element, part, OdtProperties.None, inline: false).Working(Note(element, part, text));

            if (name == Office.Annotation || name == Text.NoteBody)
                return Held(element, part, OdtProperties.None, inline: false);

            return Held(element, part, text, inline);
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

                worked ??= [.. element.Children];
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
                    made[at] = Held(cell, part, OdtProperties.None, inline: false).Working(sheet.Cell(style, part));

                    var times = Math.Clamp(int.TryParse(cell[Table.NumberColumnsRepeated], out var n) ? n : 1, 1, MostRepeated);
                    column += times;
                    continue;
                }

                made[at] = Node(child, part, OdtProperties.None, inline: false);
            }

            return (OdtElementNode)row.With(made);
        }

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

            return new OdtNoteLook(sheet.Run(citation), sheet.Run(inBody), endnote);
        }
    }
}
