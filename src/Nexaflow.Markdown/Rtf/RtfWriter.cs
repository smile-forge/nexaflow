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

    /// <summary>
    /// <paramref name="document"/> as words written into the RTF document whose head is <paramref name="into"/> — what pasting it there
    /// writes. Each block is a paragraph's words in a group of its own, set as it looks and nothing round it reaching it, a paragraph's end
    /// between one and the next; only what a paragraph holds is written, so a table's rows are lines with their cells a tab apart and a
    /// list's items lines with their markers. The faces and colours it shares with the document go by the document's numbers, and those it
    /// does not are what the fragment adds to the document's tables (<see cref="RtfFragment.Named"/>).
    /// </summary>
    public RtfFragment Fragment(ExportDocument document, RtfHeader into)
    {
        var spelling = new Spelling(_writing, into);
        spelling.Blocks(document.Blocks, new Setting(0, Cell: false));

        return spelling.Fragment(into);
    }

    /// <summary>Where a block is written: how far in, and whether in a table's cell.</summary>
    private readonly record struct Setting(int Indent, bool Cell);

    /// <summary>One document being written: its words, and the fonts and colours they have named so far.</summary>
    private sealed class Spelling
    {
        private readonly RtfWriting _writing;
        private readonly StringBuilder _body = new();

        /// <summary>Every font named, by its number — the document's own first, where the words are written into one.</summary>
        private readonly List<(int Number, string Name)> _fonts;

        /// <summary>Every colour listed, its place its number — the first the reader's own.</summary>
        private readonly List<uint?> _colours;

        /// <summary>How many of each the document named before anything was written: those after are this writing's own.</summary>
        private readonly int _fontsNamed, _coloursNamed;

        /// <summary>Whether what is written goes into a paragraph of a document rather than being a document — a paste.</summary>
        private readonly bool _inline;

        /// <summary>How many blocks have been written into a paragraph, each after the first a paragraph of its own.</summary>
        private int _placed;

        /// <summary>A document of its own, naming its two faces.</summary>
        public Spelling(RtfWriting writing)
        {
            _writing = writing;
            _fonts = [(0, writing.Face), (1, writing.CodeFace)];
            _colours = [null];
        }

        /// <summary>Words written into the document whose head is <paramref name="into"/>, using its numbers for what it names.</summary>
        public Spelling(RtfWriting writing, RtfHeader into)
        {
            _writing = writing;
            _fonts = [.. into.Fonts];
            _colours = into.Colours.Count > 0 ? [.. into.Colours] : [null];
            // A document's table that lists nothing has not even the reader's own colour in it: what is added starts with that.
            (_fontsNamed, _coloursNamed, _inline) = (_fonts.Count, into.Colours.Count == 0 ? 0 : _colours.Count, true);
        }

        /// <summary>The face code is set in, by its number.</summary>
        private int CodeFont => this.Font(_writing.CodeFace);

        /// <summary>The document whole: its head naming the fonts and colours its words use, then the words.</summary>
        public string Document()
        {
            var rtf = new StringBuilder(_body.Length + 256);
            rtf.Append(@"{\rtf1\ansi\ansicpg1252\deff0\uc1{\fonttbl").Append(this.FontEntries(0)).Append(@"}{\colortbl ").Append(this.ColourEntries(0));
            rtf.Append("}\r\n").Append(_body).Append('}');

            return rtf.ToString();
        }

        /// <summary>
        /// The words written into a document, and what its head is to name besides: the fonts and colours it did not, added to its tables —
        /// or a table of their own, where it has none.
        /// </summary>
        public RtfFragment Fragment(RtfHeader into)
        {
            var named = new List<(int At, string Text)>();
            var fonts = this.FontEntries(_fontsNamed);
            var colours = _colours.Count > Math.Max(_coloursNamed, 1) ? this.ColourEntries(_coloursNamed) : string.Empty;

            if (fonts.Length > 0) named.Add((into.FontsEnd ?? into.TablesAt, into.FontsEnd is null ? @"{\fonttbl" + fonts + "}" : fonts));
            if (colours.Length > 0) named.Add((into.ColoursEnd ?? into.TablesAt, into.ColoursEnd is null ? @"{\colortbl " + colours + "}" : colours));

            // Two tables new to the document go in the same place: one after the other, as one.
            if (named is [var first, var second] && first.At == second.At) named = [(first.At, first.Text + second.Text)];

            return new RtfFragment(_body.ToString(), named);
        }

        /// <summary>The font table's entries from the <paramref name="from"/>th on.</summary>
        private string FontEntries(int from)
        {
            var entries = new StringBuilder();
            foreach (var (number, name) in _fonts.Skip(from))
                entries.Append(@"{\f").Append(number).Append(name == _writing.CodeFace ? @"\fmodern" : @"\fnil").Append(@"\fcharset0 ")
                       .Append(RtfSpelling.Spelled(name, default)).Append(";}");

            return entries.ToString();
        }

        /// <summary>The colour table's entries from the <paramref name="from"/>th on.</summary>
        private string ColourEntries(int from)
        {
            var entries = new StringBuilder();
            foreach (var colour in _colours.Skip(from))
            {
                if (colour is { } rgb)
                    entries.Append(@"\red").Append((rgb >> 16) & 0xFF).Append(@"\green").Append((rgb >> 8) & 0xFF).Append(@"\blue").Append(rgb & 0xFF);
                entries.Append(';');
            }

            return entries.ToString();
        }

        // ── Blocks ──────────────────────────────────────────────────────────

        public void Blocks(IReadOnlyList<ExportBlock> blocks, Setting setting)
        {
            foreach (var block in blocks) this.Block(block, setting);
        }

        private void Block(ExportBlock block, Setting setting)
        {
            if (_inline)
            {
                this.Placed(block);
                return;
            }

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

        /// <summary>
        /// A block written into a paragraph of a document: its words a paragraph of their own after the first, in a group of their own that
        /// undoes the look of the words round them — and only what a paragraph can hold, a table's rows as lines with its cells a tab apart, a
        /// list's items each with its marker.
        /// </summary>
        private void Placed(ExportBlock block)
        {
            switch (block)
            {
                case ExportParagraph paragraph: this.Line(string.Empty, paragraph.Words); break;
                case ExportWords words: this.Line(string.Empty, words.Words); break;
                case ExportHeading heading: this.Line($@"\b\fs{HeadingSizes[Math.Clamp(heading.Rank, 1, HeadingSizes.Length) - 1]}", heading.Words); break;
                case ExportTerm term: this.Line(@"\b", term.Words); break;
                case ExportCaption caption: this.Line(@"\i", caption.Words); break;

                case ExportQuote quote:
                    if (quote.Callout is { } callout) this.Line($@"\b\cf{this.Colour(callout.Ink)}", [new ExportText(callout.Label)]);
                    foreach (var inner in quote.Blocks) this.Placed(inner);
                    break;

                case ExportList list:
                    foreach (var item in list.Items)
                    {
                        var marker = item.Done switch { true => "\u2611", false => "\u2610", null => item.Marker };
                        var rest = item.Blocks.Skip(1);

                        if (item.Blocks is [ExportParagraph or ExportWords, ..] && Said(item.Blocks[0]) is { } first)
                            this.Line(string.Empty, [new ExportText(marker), new ExportTab(), .. first]);
                        else
                        {
                            this.Line(string.Empty, [new ExportText(marker)]);
                            rest = item.Blocks;
                        }

                        foreach (var inner in rest) this.Placed(inner);
                    }

                    break;

                case ExportTable table:
                    foreach (var row in table.Rows)
                    {
                        var cells = new List<ExportInline>();
                        foreach (var cell in row.Cells)
                        {
                            if (cells.Count > 0) cells.Add(new ExportTab());
                            cells.AddRange(cell.Blocks.SelectMany(inner => Said(inner) ?? []));
                        }

                        this.Line(row.Head ? @"\b" : string.Empty, cells);
                    }

                    break;

                case ExportDefinitions definitions: foreach (var inner in definitions.Entries) this.Placed(inner); break;
                case ExportDescription description: foreach (var inner in description.Blocks) this.Placed(inner); break;
                case ExportFigure figure: foreach (var inner in figure.Blocks) this.Placed(inner); break;
                case ExportFooter footer: foreach (var inner in footer.Blocks) this.Placed(inner); break;

                case ExportCode code:
                    var lines = code.Text.ReplaceLineEndings("\n").Split('\n');
                    this.Line($@"\f{this.CodeFont}\fs20", [.. lines.SelectMany((line, at) => at == 0 ? [new ExportText(line)] : new ExportInline[] { new ExportBreak(Hard: true), new ExportText(line) })]);
                    break;

                case ExportDrawn drawn:
                    this.Line(string.Empty, [new ExportDrawnSpan(drawn.Drawing)]);
                    break;

                // A rule, a page's end and markup written by hand are nothing a paragraph holds.
                case ExportRule or ExportPageBreak or ExportMarkup:
                    break;
            }
        }

        /// <summary>Words written into a paragraph: a paragraph's end before them where they are not the first, set as <paramref name="settings"/> say and nothing else.</summary>
        private void Line(string settings, IReadOnlyList<ExportInline> words)
        {
            if (_placed++ > 0) _body.Append(@"\par ");

            _body.Append(@"{\b0\i0\ul0\strike0\caps0\nosupersub\cf0\highlight0").Append(settings).Append(' ');
            this.Inlines(words);
            _body.Append('}');
        }

        /// <summary>The words of a block that is only words, where it is.</summary>
        private static IReadOnlyList<ExportInline>? Said(ExportBlock block) => block switch
        {
            ExportParagraph paragraph => paragraph.Words,
            ExportWords words => words.Words,
            _ => null,
        };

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

        /// <summary>The number <paramref name="face"/> goes by — one more than any yet, where it has none.</summary>
        private int Font(string face)
        {
            foreach (var (number, name) in _fonts)
                if (string.Equals(name, face, StringComparison.OrdinalIgnoreCase)) return number;

            var next = _fonts.Count == 0 ? 0 : _fonts.Max(font => font.Number) + 1;
            _fonts.Add((next, face));
            return next;
        }

        /// <summary>The number <paramref name="argb"/> goes by in the colour table — its place, past the reader's own at nought.</summary>
        private int Colour(uint argb)
        {
            var rgb = 0xFF000000u | (argb & 0xFFFFFF);
            for (var at = 1; at < _colours.Count; at++)
                if (_colours[at] == rgb) return at;

            _colours.Add(rgb);
            return _colours.Count - 1;
        }

        private static int Twips(double ems) => (int)Math.Round(ems * TwipsPerEm);
    }
}

/// <summary>Words written into an RTF document (<see cref="RtfWriter.Fragment"/>), and what its head is to name besides.</summary>
/// <param name="Words">The words, as RTF, to go where they are written.</param>
/// <param name="Named">What goes into the document's head, and where: the fonts and colours it does not name yet, in its own tables or in tables of their own.</param>
public sealed record RtfFragment(string Words, IReadOnlyList<(int At, string Text)> Named);

