using System.Globalization;
using System.Text;

using Nexaflow.Markdown.Export;
using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Rtf;

/// <summary>What RTF is written in where the document does not say: the face of its words, and the face its code is set in.</summary>
public sealed record RtfWriting
{
    /// <summary>The face ordinary words are set in.</summary>
    public string Face { get; init; } = "Calibri";

    /// <summary>The face code is set in, every character as wide as the next.</summary>
    public string CodeFace { get; init; } = "Consolas";
}

/// <summary>
/// A document as RTF — what WordPad, Word and Outlook read as the same document, written by the export writer (IO.Documents' RtfDocumentWriter) and on a copy: its paragraphs set as their source said, its words
/// set as they look, its tables, lists, links and pictures.
///
/// <para>
/// <strong>Every run that looks a way of its own is a group of its own</strong>, so nothing it sets reaches the words after it, and
/// every paragraph starts from nothing (<c>\pard\plain</c>) and says how it is set. What a run looks like is what the reader saw:
/// its face, its size against ordinary text, its weight, its colours (<see cref="TextLook"/>); and the ways markdown marks words are
/// the same looks said in RTF's words.
/// </para>
/// <para>
/// <strong>The fonts and colours a document uses are named once</strong>, in the tables at its head, in the order it first used them.
/// The words themselves are spelled as RTF spells typed words (<see cref="RtfSpelling"/>), so a character past ASCII is the character
/// it is, and the whole of what is written is ASCII.
/// </para>
/// </summary>
public sealed class RtfWriter(RtfWriting? writing = null)
{
    /// <summary>Ordinary words' size, in half-points: twelve points.</summary>
    private const int Ordinary = 24;

    /// <summary>Twips in the size the source calls ordinary text — what a paragraph's indents and room are measured in.</summary>
    private const double TwipsPerEm = Ordinary * 10;

    /// <summary>Twips in a device-independent pixel, a ninety-sixth of an inch.</summary>
    private const double TwipsPerPixel = 15;

    /// <summary>How far a quotation, and what a term means, stand in from the words round them.</summary>
    private const int Inset = 720;

    /// <summary>How far an item's words stand in from its marker.</summary>
    private const int Hang = 360;

    /// <summary>How wide a table is drawn across the page.</summary>
    private const int TableWidth = 9360;

    /// <summary>Each heading's size, in half-points, by rank.</summary>
    private static readonly int[] HeadingSizes = [40, 32, 28, 26, 24, 22];

    private const uint LinkInk = 0xFF0563C1;
    private const uint MarkWash = 0xFFFFFF00;

    private readonly RtfWriting _writing = writing ?? new RtfWriting();

    /// <summary><paramref name="document"/> as RTF.</summary>
    public string Written(ExportDocument document)
    {
        var spelling = new Spelling(_writing);
        spelling.Blocks(document.Blocks, new Setting(0, Cell: false));

        return spelling.Document();
    }

    /// <summary>Where a block is written: how far in, and whether in a table's cell.</summary>
    private readonly record struct Setting(int Indent, bool Cell);

    /// <summary>One document being written: its words, and the fonts and colours they have named so far.</summary>
    private sealed class Spelling(RtfWriting writing)
    {
        private readonly StringBuilder _body = new();
        private readonly List<string> _fonts = [writing.Face, writing.CodeFace];
        private readonly List<uint> _colours = [];

        private const int CodeFont = 1;

        /// <summary>The document whole: its head naming the fonts and colours its words use, then the words.</summary>
        public string Document()
        {
            var rtf = new StringBuilder(_body.Length + 256);
            rtf.Append(@"{\rtf1\ansi\ansicpg1252\deff0\uc1{\fonttbl");

            for (var at = 0; at < _fonts.Count; at++)
                rtf.Append(@"{\f").Append(at).Append(at == CodeFont ? @"\fmodern" : @"\fnil").Append(@"\fcharset0 ")
                   .Append(RtfSpelling.Spelled(_fonts[at], default)).Append(";}");

            rtf.Append(@"}{\colortbl ;");
            foreach (var colour in _colours)
                rtf.Append(@"\red").Append((colour >> 16) & 0xFF).Append(@"\green").Append((colour >> 8) & 0xFF).Append(@"\blue").Append(colour & 0xFF).Append(';');

            rtf.Append("}\r\n").Append(_body).Append('}');
            return rtf.ToString();
        }

        // ── Blocks ──────────────────────────────────────────────────────────

        public void Blocks(IReadOnlyList<ExportBlock> blocks, Setting setting)
        {
            foreach (var block in blocks) this.Block(block, setting);
        }

        private void Block(ExportBlock block, Setting setting)
        {
            switch (block)
            {
                case ExportParagraph paragraph:
                    this.Paragraph(setting, paragraph.Look, string.Empty, paragraph.Words);
                    break;

                case ExportWords words:
                    this.Paragraph(setting, null, string.Empty, words.Words);
                    break;

                case ExportHeading heading:
                    var rank = Math.Clamp(heading.Rank, 1, HeadingSizes.Length);
                    this.Paragraph(setting, null, $@"\sb240\sa120\keepn\outlinelevel{rank - 1}\b\fs{HeadingSizes[rank - 1]} ", heading.Words);
                    break;

                case ExportRule:
                    this.Opened(setting, null);
                    _body.Append(@"\brdrb\brdrs\brdrw10\brsp20 ");
                    this.Ended();
                    break;

                case ExportPageBreak:
                    _body.Append("\\page\r\n");
                    break;

                case ExportQuote quote:
                    if (quote.Callout is { } callout)
                        this.Paragraph(setting with { Indent = setting.Indent + Inset }, null, $@"\b\cf{this.Colour(callout.Ink)} ", [new ExportText(callout.Label)]);

                    this.Blocks(quote.Blocks, setting with { Indent = setting.Indent + Inset });
                    break;

                case ExportList list:
                    foreach (var item in list.Items) this.Item(item, setting);
                    break;

                case ExportTable table:
                    this.Table(table, setting);
                    break;

                case ExportDefinitions definitions:
                    this.Blocks(definitions.Entries, setting);
                    break;

                case ExportTerm term:
                    this.Paragraph(setting, null, @"\b ", term.Words);
                    break;

                case ExportDescription description:
                    this.Blocks(description.Blocks, setting with { Indent = setting.Indent + Inset });
                    break;

                case ExportFigure figure:
                    this.Blocks(figure.Blocks, setting);
                    break;

                case ExportCaption caption:
                    this.Paragraph(setting, null, @"\i ", caption.Words);
                    break;

                case ExportFooter footer:
                    this.Blocks(footer.Blocks, setting);
                    break;

                case ExportCode code:
                    this.Code(code.Text, setting);
                    break;

                case ExportDrawn drawn:
                    if (drawn.Drawing.Picture is { } picture)
                    {
                        this.Opened(setting, null);
                        this.Picture(picture);
                        this.Ended();
                    }
                    else
                    {
                        this.Code(drawn.Drawing.Source, setting);
                    }

                    break;

                // Markup written by hand is a format of its own, which RTF is not.
                case ExportMarkup:
                    break;
            }
        }

        /// <summary>A paragraph: set as <paramref name="look"/> says, its own settings after that, then its words.</summary>
        private void Paragraph(Setting setting, ParagraphLook? look, string settings, IReadOnlyList<ExportInline> words, string? marker = null)
        {
            this.Opened(setting, look);
            _body.Append(settings);

            if (marker is not null)
            {
                this.Text(marker);
                _body.Append(@"\tab ");
            }

            this.Inlines(words);
            this.Ended();
        }

        /// <summary>A paragraph begun from nothing, in a cell where it is in one, standing in and set as <paramref name="look"/> says.</summary>
        private void Opened(Setting setting, ParagraphLook? look, int hanging = 0)
        {
            _body.Append(@"\pard\plain");
            if (setting.Cell) _body.Append(@"\intbl");

            var indent = setting.Indent + Twips(look?.Indent ?? 0);
            if (indent != 0) _body.Append(@"\li").Append(indent);
            if (hanging != 0) _body.Append(@"\fi").Append(-hanging);
            else if (look is { FirstLine: not 0 }) _body.Append(@"\fi").Append(Twips(look.FirstLine));

            if (look is not null)
            {
                _body.Append(look.Align switch
                {
                    ParagraphAlign.Centre => @"\qc",
                    ParagraphAlign.End => @"\qr",
                    ParagraphAlign.Justified => @"\qj",
                    _ => @"\ql",
                });

                if (look.EndIndent != 0) _body.Append(@"\ri").Append(Twips(look.EndIndent));
                if (look.Before != 0) _body.Append(@"\sb").Append(Twips(look.Before));
                if (look.After != 0) _body.Append(@"\sa").Append(Twips(look.After));
                foreach (var stop in look.Stops) _body.Append(@"\tx").Append(Twips(stop));
            }

            _body.Append(@"\f0\fs").Append(Ordinary).Append(' ');
        }

        /// <summary>The end of a paragraph — which, where it is the last of a cell, the cell turns into the end of the cell (<see cref="Cell"/>).</summary>
        private void Ended() => _body.Append(ParagraphMark);

        private const string ParagraphMark = "\\par\r\n";

        /// <summary>Whether what was written last is a paragraph's end.</summary>
        private bool EndsAParagraph() =>
            _body.Length >= ParagraphMark.Length && _body.ToString(_body.Length - ParagraphMark.Length, ParagraphMark.Length) == ParagraphMark;

        private void Item(ExportItem item, Setting setting)
        {
            var inside = setting with { Indent = setting.Indent + Hang };
            var marker = item.Done switch
            {
                true => "\u2611",
                false => "\u2610",
                null => item.Marker,
            };

            var first = true;
            foreach (var block in item.Blocks)
            {
                if (first && block is ExportParagraph or ExportWords)
                {
                    var (look, words) = block is ExportParagraph paragraph ? (paragraph.Look, paragraph.Words) : (null, ((ExportWords)block).Words);
                    this.Opened(inside, look, hanging: Hang);
                    this.Text(marker);
                    _body.Append(@"\tab ");
                    this.Inlines(words);
                    this.Ended();
                }
                else if (first)
                {
                    this.Opened(inside, null, hanging: Hang);
                    this.Text(marker);
                    this.Ended();
                    this.Block(block, inside);
                }
                else
                {
                    this.Block(block, inside);
                }

                first = false;
            }
        }

        private void Code(string text, Setting setting)
        {
            this.Opened(setting, null);
            _body.Append(@"\f").Append(CodeFont).Append(@"\fs20 ");

            var lines = text.ReplaceLineEndings("\n").Split('\n');
            for (var at = 0; at < lines.Length; at++)
            {
                if (at > 0) _body.Append(@"\line ");
                this.Text(lines[at]);
            }

            this.Ended();
        }

        // ── Tables ──────────────────────────────────────────────────────────

        /// <summary>
        /// A table, a row at a time: each cell as wide as the columns it covers, and a cell covering rows below it going on down through
        /// them — the first of them marked as starting that, the rest as carrying it on.
        /// </summary>
        private void Table(ExportTable table, Setting setting)
        {
            var columns = Math.Max(1, table.Columns);
            var width = TableWidth / columns;
            var down = new List<(int Column, int Across, int Until)>();

            for (var at = 0; at < table.Rows.Count; at++)
            {
                var row = table.Rows[at];
                var placed = new List<(int Column, int Across, ExportCell? Cell, bool Starts)>();

                // The columns a cell from a row above still covers, then this row's cells in the columns left.
                var taken = down.Where(cell => cell.Until > at).ToList();
                foreach (var (column, across, _) in taken) placed.Add((column, across, null, false));

                var next = 0;
                foreach (var cell in row.Cells)
                {
                    while (taken.Any(over => next >= over.Column && next < over.Column + over.Across)) next++;

                    placed.Add((next, cell.Across, cell, cell.Down > 1));
                    if (cell.Down > 1) down.Add((next, cell.Across, at + cell.Down));
                    next += Math.Max(1, cell.Across);
                }

                placed.Sort((a, b) => a.Column.CompareTo(b.Column));

                _body.Append(@"\trowd\trgaph108");
                if (row.Head) _body.Append(@"\trhdr");
                if (setting.Indent != 0) _body.Append(@"\trleft").Append(setting.Indent);

                foreach (var (column, across, cell, starts) in placed)
                {
                    if (cell is null) _body.Append(@"\clvmrg");
                    else if (starts) _body.Append(@"\clvmgf");

                    _body.Append(@"\cellx").Append(setting.Indent + ((column + Math.Max(1, across)) * width));
                }

                _body.Append("\r\n");

                foreach (var (_, _, cell, _) in placed) this.Cell(cell, row.Head);

                _body.Append("\\row\r\n");
            }
        }

        /// <summary>One cell: its blocks as paragraphs of the cell, the last ended as the cell — or an empty one, covered from above.</summary>
        private void Cell(ExportCell? cell, bool head)
        {
            var setting = new Setting(0, Cell: true);
            var blocks = cell?.Blocks ?? [];

            for (var at = 0; at < blocks.Count; at++)
            {
                this.Block(blocks[at], setting);

                // The last paragraph of a cell ends the cell rather than a paragraph.
                if (at == blocks.Count - 1 && this.EndsAParagraph())
                {
                    _body.Length -= ParagraphMark.Length;
                    _body.Append("\\cell\r\n");
                    return;
                }
            }

            _body.Append(@"\pard\plain\intbl");
            if (head) _body.Append(@"\b");
            _body.Append("\\cell\r\n");
        }

        // ── Runs of a line ──────────────────────────────────────────────────

        private void Inlines(IReadOnlyList<ExportInline> runs)
        {
            foreach (var run in runs) this.Inline(run);
        }

        private void Inline(ExportInline run)
        {
            switch (run)
            {
                case ExportText text:
                    this.Text(text.Text);
                    break;

                case ExportStyled styled:
                    _body.Append('{').Append(styled.Style switch
                    {
                        ExportStyle.Strong => @"\b ",
                        ExportStyle.Emphasis or ExportStyle.Citation => @"\i ",
                        ExportStyle.Strike => @"\strike ",
                        ExportStyle.Insert => @"\ul ",
                        ExportStyle.Sub => @"\sub ",
                        ExportStyle.Sup => @"\super ",
                        ExportStyle.Mark => $@"\highlight{this.Colour(MarkWash)} ",
                        _ => string.Empty,
                    });
                    this.Inlines(styled.Words);
                    _body.Append('}');
// src/Nexaflow.IO.Documents/RtfDocumentWriter.cs:421-538   file:src/Nexaflow.IO.Documents/RtfDocumentWriter.cs
                    break;

                case ExportLooked looked:
                    _body.Append('{').Append(this.Look(looked.Look)).Append(' ');
                    this.Inlines(looked.Words);
                    _body.Append('}');
                    break;

                case ExportCodeSpan code:
                    _body.Append(@"{\f").Append(CodeFont).Append(' ');
                    this.Text(code.Text);
                    _body.Append('}');
                    break;

                case ExportLink link:
                    _body.Append(@"{\field{\*\fldinst{HYPERLINK """);
                    this.Text(link.Destination.Replace("\"", "%22", StringComparison.Ordinal));
                    _body.Append(@"""}}{\fldrslt{\ul\cf").Append(this.Colour(LinkInk)).Append(' ');
                    this.Inlines(link.Words);
                    _body.Append("}}}");
                    break;

                case ExportImage image:
                    this.Inlines(image.Words);
                    break;

                case ExportBreak { Hard: true }:
                    _body.Append(@"\line ");
                    break;

                case ExportBreak:
                    _body.Append(' ');
                    break;

                case ExportTab:
                    _body.Append(@"\tab ");
                    break;

                case ExportAbbreviation abbreviation:
                    this.Text(abbreviation.Text);
                    break;

                case ExportDrawnSpan drawn:
                    if (drawn.Drawing.Picture is { } picture) this.Picture(picture);
                    else this.Inline(new ExportCodeSpan(drawn.Drawing.Source));
                    break;

                // Markup written by hand is a format of its own, which RTF is not.
                case ExportMarkupSpan:
                    break;
            }
        }

        /// <summary>How a run that looks a way of its own is set, in control words: its face, size, weight, lines, case, script and colours.</summary>
        private string Look(TextLook look)
        {
            var set = new StringBuilder();

            if (look.Font is { Length: > 0 } face) set.Append(@"\f").Append(this.Font(face));
            if (look.Scale != 1) set.Append(@"\fs").Append(Math.Max(1, (int)Math.Round(Ordinary * look.Scale)));
            if (look.Bold) set.Append(@"\b");
            if (look.Italic) set.Append(@"\i");
            if (look.Underline) set.Append(@"\ul");
            if (look.Strike) set.Append(@"\strike");
            if (look.Capitals) set.Append(@"\caps");
            if (look.Script == TextScript.Sub) set.Append(@"\sub");
            if (look.Script == TextScript.Super) set.Append(@"\super");
            if (look.Ink is { } ink) set.Append(@"\cf").Append(this.Colour(ink));
            if (look.Wash is { } wash) set.Append(@"\highlight").Append(this.Colour(wash));

            return set.ToString();
        }

        /// <summary>A picture, as the PNG it was drawn as, at the size it was drawn.</summary>
        private void Picture(ExportPicture picture)
        {
            _body.Append(@"{\pict\pngblip\picwgoal").Append((int)Math.Round(picture.Width * TwipsPerPixel))
                 .Append(@"\pichgoal").Append((int)Math.Round(picture.Height * TwipsPerPixel)).Append("\r\n");

            for (var at = 0; at < picture.Png.Length; at++)
            {
                _body.Append(picture.Png[at].ToString("x2", CultureInfo.InvariantCulture));
                if (at % 64 == 63) _body.Append("\r\n");
            }

            _body.Append('}');
        }

        /// <summary>Words, spelled as RTF spells them — after a control word this always ended with its space or a brace.</summary>
        private void Text(string words) => _body.Append(RtfSpelling.Spelled(words, default));

        private int Font(string face)
        {
            var at = _fonts.FindIndex(named => string.Equals(named, face, StringComparison.OrdinalIgnoreCase));
            if (at >= 0) return at;

            _fonts.Add(face);
            return _fonts.Count - 1;
        }

        /// <summary>Where <paramref name="argb"/> is in the colour table — the first entry is the reader's own, so the first named is one.</summary>
        private int Colour(uint argb)
        {
            var rgb = argb & 0xFFFFFF;
            var at = _colours.IndexOf(rgb);
            if (at < 0)
            {
                _colours.Add(rgb);
                at = _colours.Count - 1;
            }

            return at + 1;
        }

        private static int Twips(double ems) => (int)Math.Round(ems * TwipsPerEm);
    }
}

