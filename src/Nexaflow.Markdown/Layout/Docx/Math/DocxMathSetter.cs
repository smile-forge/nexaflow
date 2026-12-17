using System.Text;
using Nexaflow.Fonts;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Layout.Maths;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// The style a piece of a formula is set in: as a display or in a line, how many levels of script down — each smaller, by the face's own
/// percentages — and whether it is cramped, its superscripts kept lower, as what stands under a bar or a radical is.
/// </summary>
internal readonly record struct MathStyle(bool Display, int Depth, bool Cramped)
{
    /// <summary>What a fraction's numerator is set in: a display's in the style of a line, a line's a level of script down — or that, where fractions are set small.</summary>
    public MathStyle Numerator(bool small) => Display && !small ? new MathStyle(false, Depth, Cramped) : new MathStyle(false, Math.Min(2, Depth + 1), Cramped);

    /// <summary>What a fraction's denominator is set in: as its numerator, cramped.</summary>
    public MathStyle Denominator(bool small) => Numerator(small) with { Cramped = true };

    public MathStyle Superscript() => new(false, Math.Min(2, Depth + 1), Cramped);

    public MathStyle Subscript() => new(false, Math.Min(2, Depth + 1), true);

    public MathStyle Crowded() => this with { Cramped = true };

    /// <summary>The style an argument <paramref name="size"/> levels larger (less than nought, smaller) is set in.</summary>
    public MathStyle Sized(int size) => size == 0 ? this : this with { Depth = Math.Clamp(Depth - size, 0, 2) };
}

/// <summary>
/// Sets a document's formulas as Word sets them — natively, from the formula's own structure (<see cref="DocxMathNode"/>), in the document's
/// maths face and by the constants its OpenType MATH table holds (<see cref="DocxMathFont"/>): fractions, radicals, n-ary operators and
/// their limits, scripts, delimiters growing with what they hold, matrices and equation arrays, accents, bars, boxes, group characters,
/// limits, functions and phantoms, with TeX's spacing between the pieces of a row, which Word's follows. A formula in a line of text is set
/// in the style of a line; one standing apart as a display, its lines broken where its runs say and aligned as they say, set on its line as
/// its paragraph of formulas justifies it.
///
/// <para>
/// Every character a run writes is laid as words standing for the element it was written in (<c>m:t</c>), mapped letter by letter to what it
/// was written as, so a caret and a selection work inside a formula; what the structure draws — a bar, a radical's sign, a delimiter, an
/// operator a property names — stands for nothing written.
/// </para>
/// </summary>
internal sealed partial class DocxMathSetter(DocxTypesetting types)
{
    private readonly Dictionary<string, DocxMathFont> _fonts = new(StringComparer.OrdinalIgnoreCase);

    private ILayoutMedium Medium => types.Medium;

    /// <summary>Where a piece of a formula is set: in which style, what its marks are set in, in which face, by which settings, and whether in an array whose rows align at <c>&amp;</c>.</summary>
    private readonly record struct Setting(MathStyle Style, DocxRunLook Look, DocxMathFont Font, DocxMathSettings Settings, bool InArray);

    /// <summary>What a piece of a row says about the row beyond itself.</summary>
    [Flags]
    private enum RowMarks
    {
        None = 0,

        /// <summary>A display formula's line breaks before it.</summary>
        Breaks = 1,

        /// <summary>The formulas of a paragraph of them align at it.</summary>
        Aligns = 2,

        /// <summary>It is where an array's row is cut into columns.</summary>
        Column = 4,
    }

    /// <summary>A piece of a row, what it says of the row, and — where a line breaks before it — under which operator of the first line that line is set.</summary>
    private readonly record struct RowItem(MathBox Box, RowMarks Marks, int BreakAlignment);

    /// <summary>The pieces of a row as they are gathered, with what a run that wrote nothing said of the piece after it.</summary>
    private sealed class Gathering
    {
        private RowMarks _pending;
        private int _pendingAlignment;

        public List<RowItem> Items { get; } = [];

        public void Add(MathBox box, RowMarks marks = RowMarks.None)
        {
            Items.Add(new RowItem(box, marks | _pending, _pendingAlignment));
            _pending = RowMarks.None;
            _pendingAlignment = 0;
        }

        /// <summary>What the next piece gathered says of the row.</summary>
        public void Mark(RowMarks marks, int alignment)
        {
            _pending |= marks;
            if (alignment != 0) _pendingAlignment = alignment;
        }
    }

    /// <summary>
    /// A row as set: its pieces, each where it stands across; how wide it is and how far it reaches; which of its pieces cut it into an
    /// array's columns; where the formulas of a paragraph align on it; where its operators stand, for a line broken under one.
    /// </summary>
    private sealed record Row(IReadOnlyList<(MathBox Box, double X)> Pieces, double Width, double Height, double Depth, IReadOnlyList<int> Columns,
                              double? Aligned, IReadOnlyList<double> Operators, MathClass Left, MathClass Right, double Italic)
    {
        public MathBox Box => Pieces is [{ X: 0 } only] && Columns.Count == 0
            ? only.Box
            : new MathGroup([.. Pieces.Select(piece => (piece.Box, piece.X, 0.0))])
            {
                Width = Width, Height = Height, Depth = Depth, Italic = Italic, Left = Left, Right = Right,
            };

        /// <summary>The pieces from the column marker at <paramref name="from"/> to the one at <paramref name="to"/>, as one box starting where the first stands.</summary>
        public MathBox Between(int from, int to)
        {
            var start = from < 0 ? 0 : Pieces[from].X;
            var end = to >= Pieces.Count ? Width : Pieces[to].X;
            var height = 0.0;
            var depth = 0.0;
            var held = new List<(MathBox, double, double)>();
            for (var at = from + 1; at < Math.Min(to, Pieces.Count); at++)
            {
                var (box, x) = Pieces[at];
                held.Add((box, x - start, 0));
                height = Math.Max(height, box.Height);
                depth = Math.Max(depth, box.Depth);
            }

            return new MathGroup(held) { Width = Math.Max(0, end - start), Height = height, Depth = depth };
        }
    }

    /// <summary>
    /// What <paramref name="node"/> sets on its line: a formula in a line of text as big as it is set, its baseline the line's; a paragraph of
    /// formulas as wide as its widest line and the margins the settings keep, justified on its line as the paragraph says.
    /// </summary>
    public DocxObjectInline Set(ContentPart part, DocxMathNode node, DocxRunLook? look)
    {
        var font = Font(node.Settings.Font);
        var setting = new Setting(new MathStyle(node.Display, 0, false), node.Look, font, node.Settings, InArray: false);

        if (!node.IsParagraph)
            return Placed(part, look ?? node.Look, Compose(Gathered(part, setting).Items, setting).Box, null);

        var (box, justification) = Paragraph(part, node, setting);
        return Placed(part, look ?? node.Look, box, justification);
    }

    private static DocxObjectInline Placed(ContentPart part, DocxRunLook look, MathBox box, string? justification) =>
        new(part, look, box.Width, box.Height, (build, at) =>
        {
            var index = build.Open(DocxMathPieceKinds.Formula, part, at, LayoutStops.None);
            build.Covers(new LayoutRect(0, 0, box.Width, box.Height + box.Depth));
            box.Emit(build, 0, box.Height);
            build.Close();
            return index;
        })
        {
            Depth = box.Depth,
            Justification = justification,
        };

    // ── A paragraph of formulas ─────────────────────────────────────────────

    /// <summary>
    /// A paragraph of formulas: each formula broken into lines where its runs say, each later line set under the operator its break names —
    /// else set in, or against the end of the first; the formulas aligned where their runs say and justified among themselves as the
    /// paragraph says; one under another with the room the settings keep between them, and the margins they keep either side.
    /// </summary>
    private (MathBox Box, string Justification) Paragraph(ContentPart part, DocxMathNode node, Setting setting)
    {
        var settings = node.Settings;
        var formulas = new List<(ContentPart Part, List<(Row Row, double X)> Lines, double Width, double Shift)>();

        foreach (var child in part.Children)
        {
            if (child.Node is not DocxMathNode { Ignored: false } formula) continue;

            var own = setting with { Style = new MathStyle(formula.Display, 0, false) };
            var rows = Lines(Gathered(child, own).Items, own);
            if (rows.Count == 0) continue;

            var first = rows[0].Row;
            var lines = new List<(Row, double)> { (first, 0) };
            for (var at = 1; at < rows.Count; at++)
            {
                var (row, alignment) = rows[at];
                var x = alignment > 0 && alignment <= first.Operators.Count ? first.Operators[alignment - 1]
                        : settings.WrapRight ? Math.Max(0, first.Width - row.Width)
                        : DocxUnits.Dip(settings.WrapIndent);
                lines.Add((row, x));
            }

            formulas.Add((child, lines, lines.Max(line => line.Item2 + line.Item1.Width), 0));
        }

        // Formulas whose runs say where they align are set with those places under one another.
        if (formulas.Count > 1 && formulas.All(formula => formula.Lines[0].Row.Aligned is not null))
        {
            var target = formulas.Max(formula => formula.Lines[0].Row.Aligned!.Value);
            for (var at = 0; at < formulas.Count; at++)
            {
                var (formulaPart, lines, width, _) = formulas[at];
                var shift = target - lines[0].Row.Aligned!.Value;
                formulas[at] = (formulaPart, lines, width, shift);
            }
        }

        var group = formulas.Count == 0 ? 0 : formulas.Max(formula => formula.Shift + formula.Width);
        var justification = node.Justification;

        var size = Size(setting);
        var leading = setting.Font.Constant(MathConstant.MathLeading, size);
        var margin = DocxUnits.Dip(settings.LeftMargin);
        var items = new List<(MathBox, double, double)>();
        var y = DocxUnits.Dip(settings.Before);
        var top = y;
        var bottom = y;
        var started = false;

        foreach (var (formulaPart, lines, width, shift) in formulas)
        {
            var across = justification switch
            {
                "center" => (group - width) / 2,
                "right" => group - width,
                "left" => 0,
                _ => shift,
            };

            // The formula's own lines, its first on its baseline.
            var held = new List<(MathBox, double, double)>();
            var baseline = 0.0;
            var height = lines[0].Row.Height;
            var depth = 0.0;
            for (var at = 0; at < lines.Count; at++)
            {
                var (row, x) = lines[at];
                if (at > 0) baseline += lines[at - 1].Row.Depth + DocxUnits.Dip(settings.Within) + leading + row.Height;
                held.Add((row.Box, x, baseline));
                depth = baseline + row.Depth;
            }

            var inner = new MathGroup(held) { Width = width, Height = height, Depth = depth };

            if (started) y += DocxUnits.Dip(settings.Between) + leading + height;
            else
            {
                y += height;
                top = y;
                started = true;
            }

            items.Add((new MathFormula(inner, formulaPart) { Width = width, Height = height, Depth = depth }, margin + across, y - top));
            y += depth;
            bottom = y;
        }

        var above = top;
        var below = bottom - top + DocxUnits.Dip(settings.After);
        var box = new MathGroup(items)
        {
            Width = margin + group + DocxUnits.Dip(settings.RightMargin),
            Height = above,
            Depth = below,
        };

        return (box, justification is "centerGroup" ? "center" : justification);
    }

    /// <summary>
    /// A display formula's pieces broken into its lines where its runs say — a binary operator the line breaks at kept before the break,
    /// after it, or both, as the settings say — each line with the operator of the first it is set under.
    /// </summary>
    private List<(Row Row, int Alignment)> Lines(List<RowItem> items, Setting s)
    {
        var lines = new List<(Row, int)>();
        var line = new List<RowItem>();
        var alignment = 0;

        foreach (var item in items)
        {
            if ((item.Marks & RowMarks.Breaks) == 0 || line.Count == 0)
            {
                line.Add(item);
                continue;
            }

            var operatorAt = item.Box.Left == MathClass.Binary;
            var kept = item with { Marks = item.Marks & ~RowMarks.Breaks };

            if (operatorAt && s.Settings.BreakBinary == "after")
            {
                line.Add(kept);
                lines.Add((Compose(line, s, continues: lines.Count > 0), alignment));
                line = [];
                alignment = item.BreakAlignment;
                continue;
            }

            if (operatorAt && s.Settings.BreakBinary == "repeat")
            {
                var (ending, starting) = Repeated(kept, s);
                line.Add(ending);
                lines.Add((Compose(line, s, continues: lines.Count > 0), alignment));
                line = [starting];
                alignment = item.BreakAlignment;
                continue;
            }

            lines.Add((Compose(line, s, continues: lines.Count > 0), alignment));
            line = [kept];
            alignment = item.BreakAlignment;
        }

        if (line.Count > 0) lines.Add((Compose(line, s, continues: lines.Count > 0), alignment));
        return lines;
    }

    /// <summary>
    /// A binary operator a line breaks at, written at the end of the line and again at the start of the next: as written both times — save a
    /// minus, which the settings may write as a plus on one side.
    /// </summary>
    private (RowItem Ending, RowItem Starting) Repeated(RowItem item, Setting s)
    {
        var minus = item.Box is MathWords { Glyphs.Text: var text } && text.Trim() is "-" or "\u2212";
        if (!minus) return (item, item);

        var plus = item with { Box = Character('+', s, MathClass.Binary) };
        return s.Settings.BreakSubtraction switch
        {
            "-+" => (item, plus),
            "+-" => (plus, item),
            _ => (item, item),
        };
    }

    // ── Rows ────────────────────────────────────────────────────────────────

    /// <summary>The pieces of the row <paramref name="holder"/> holds — its runs' text and the parts of its structure — in the order written.</summary>
    private Gathering Gathered(ContentPart holder, Setting s)
    {
        var gathering = new Gathering();
        Gather(holder, s, gathering);
        return gathering;
    }

    private void Gather(ContentPart holder, Setting s, Gathering into)
    {
        foreach (var child in holder.Children)
        {
            switch (child.Node)
            {
                case DocxMathRun { Ignored: false } run:
                    RunPieces(child, run, s, into);
                    break;

                case DocxMathElement { Ignored: false, Construct: DocxMathArgument or DocxMathMatrixRow }:
                    Gather(child, s, into);
                    break;

                case DocxMathElement { Ignored: false } element:
                    var marks = element.Construct switch
                    {
                        DocxMathBox { Breaks: true, Aligns: true } => RowMarks.Breaks | RowMarks.Aligns,
                        DocxMathBox { Breaks: true } => RowMarks.Breaks,
                        DocxMathBox { Aligns: true } => RowMarks.Aligns,
                        _ => RowMarks.None,
                    };
                    into.Add(Structure(child, element, s), marks);
                    break;

                case DocxMathNode { Ignored: false }:
                    Gather(child, s, into);
                    break;

                case DocxElement { Ignored: false, Space: DocxSpaces.W, Local: "ins" or "moveTo" or "del" or "moveFrom" or "customXml" or "smartTag" or "sdt" or "sdtContent" }:
                    Gather(child, s, into);
                    break;
            }
        }
    }

    /// <summary>The row an argument holds, set in the style its size says, as one box — nothing, where nothing is written in it.</summary>
    private MathBox Argument(ContentPart? argument, Setting s) => argument is null ? MathSpace.Of(0) : Compose(Gathered(argument, Sized(argument, s)).Items, Sized(argument, s)).Box;

    /// <summary>The setting the argument <paramref name="argument"/> is set in: larger or smaller as its size says.</summary>
    private static Setting Sized(ContentPart argument, Setting s) =>
        argument.Node is DocxMathElement { Construct: DocxMathArgument { Size: not 0 and var size } } ? s with { Style = s.Style.Sized(size) } : s;

    /// <summary>
    /// The pieces of a row set one after another, with the room TeX puts between pieces of their classes — a binary operator with nothing to
    /// operate on set as an ordinary piece, and in scripts only the thin spaces kept. <paramref name="continues"/> says the row carries a line
    /// on, so what starts it follows something.
    /// </summary>
    private Row Compose(IReadOnlyList<RowItem> items, Setting s, bool continues = false)
    {
        var count = items.Count;
        var lefts = new MathClass[count];
        var rights = new MathClass[count];
        for (var at = 0; at < count; at++)
        {
            lefts[at] = items[at].Box.Left;
            rights[at] = items[at].Box.Right;
        }

        // A binary operator first, or after an operator, a relation, an opening or punctuation, is ordinary; and so is one before a
        // relation, a closing or punctuation, or last.
        var previous = -1;
        for (var at = 0; at < count; at++)
        {
            if (lefts[at] == MathClass.None) continue;

            if (lefts[at] == MathClass.Binary)
            {
                var before = previous < 0 ? (continues ? MathClass.Ordinary : MathClass.Opening) : rights[previous];
                if (before is MathClass.Binary or MathClass.Operator or MathClass.Relation or MathClass.Opening or MathClass.Punctuation)
                    lefts[at] = rights[at] = MathClass.Ordinary;
            }

            if (previous >= 0 && rights[previous] == MathClass.Binary && lefts[at] is MathClass.Relation or MathClass.Closing or MathClass.Punctuation)
                lefts[previous] = rights[previous] = MathClass.Ordinary;

            previous = at;
        }

        if (previous >= 0 && rights[previous] == MathClass.Binary) lefts[previous] = rights[previous] = MathClass.Ordinary;

        var mu = Size(s) / 18;
        var scripted = s.Style.Depth > 0;
        var pieces = new List<(MathBox, double)>(count);
        var columns = new List<int>();
        var operators = new List<double>();
        double? aligned = null;
        var x = 0.0;
        var height = 0.0;
        var depth = 0.0;
        var last = -1;
        var first = -1;

        for (var at = 0; at < count; at++)
        {
            var (box, marks, _) = items[at];
            if (lefts[at] != MathClass.None)
            {
                if (last >= 0) x += Spacing(rights[last], lefts[at], scripted) * mu;
                if (first < 0) first = at;
                last = at;
            }

            if ((marks & RowMarks.Column) != 0) columns.Add(pieces.Count);
            if ((marks & RowMarks.Aligns) != 0 && aligned is null) aligned = x;
            if (lefts[at] is MathClass.Binary or MathClass.Relation) operators.Add(x);

            pieces.Add((box, x));
            x += box.Width;
            height = Math.Max(height, box.Height);
            depth = Math.Max(depth, box.Depth);
        }

        return new Row(pieces, x, height, depth, columns, aligned, operators,
                       first < 0 ? MathClass.Ordinary : lefts[first], last < 0 ? MathClass.Ordinary : rights[last],
                       last >= 0 && last == count - 1 ? items[last].Box.Italic : 0);
    }

    /// <summary>
    /// The room between a piece of class <paramref name="left"/> and one of class <paramref name="right"/> after it, in eighteenths of an em —
    /// TeX's table (The TeXbook, chapter 18): a thin space, a medium one or a thick one, all but the thin ones dropped in scripts.
    /// </summary>
    private static double Spacing(MathClass left, MathClass right, bool scripted)
    {
        if (left > MathClass.Inner || right > MathClass.Inner) return 0;

        var code = Spaces[(int)left, (int)right];
        if (code < 0 && scripted) return 0;

        return Math.Abs(code) switch
        {
            1 => 3,
            2 => 4,
            3 => 5,
            _ => 0,
        };
    }

    /// <summary>TeX's spacing between classes — ordinary, operator, binary, relation, opening, closing, punctuation, inner — a negative entry kept only outside scripts.</summary>
    private static readonly sbyte[,] Spaces =
    {
        { 0, 1, -2, -3, 0, 0, 0, -1 },
        { 1, 1, 0, -3, 0, 0, 0, -1 },
        { -2, -2, 0, 0, -2, 0, 0, -2 },
        { -3, -3, 0, 0, -3, 0, 0, -3 },
        { 0, 0, 0, 0, 0, 0, 0, 0 },
        { 0, 1, -2, -3, 0, 0, 0, -1 },
        { -1, -1, 0, -1, -1, -1, -1, -1 },
        { -1, 1, -2, -3, -1, 0, -1, -1 },
    };

    // ── Text ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The pieces a run's text comes to: ordinary characters together, each operator, relation, delimiter and punctuation on its own, each
    /// letter as the run's maths style draws it — and, in an array, each <c>&amp;</c> a place its rows align at, drawn as nothing.
    /// </summary>
    private void RunPieces(ContentPart part, DocxMathRun run, Setting s, Gathering into)
    {
        var style = run.Style;
        into.Mark((style.Breaks ? RowMarks.Breaks : RowMarks.None) | (style.Aligns ? RowMarks.Aligns : RowMarks.None), style.BreakAlignment ?? 0);

        foreach (var piece in part.Children)
        {
            if (piece.Node is not DocxElement { Ignored: false, Space: DocxSpaces.M, Local: "t" } element) continue;
            if (DocxInlines.Words(piece, element, run.Look) is not { } words) continue;

            if (style.Normal) into.Add(Normal(piece, words, run, s));
            else MathText(piece, words, run, s, into);
        }
    }

    /// <summary>Ordinary text in a formula (<c>m:nor</c>): set as the run's own look sets text, at the size the formula sets it at.</summary>
    private MathBox Normal(ContentPart part, DocxWordsInline words, DocxMathRun run, Setting s)
    {
        var size = Size(run.Look, s);
        var type = types.Type(run.Look, DocxTypesetting.ScriptOf(words.Text[0], run.Look.Fonts?.Hint));
        var glyphs = Medium.Shape(words.Text, type.Face, size, type.Ink);
        var (height, depth) = Reach(s.Font, type.Face, words.Text, size, glyphs);

        return new MathWords(glyphs, part, new LayoutLetters(words.From, words.To), type.Ink)
        {
            Width = glyphs.WidthWithSpace,
            Height = height,
            Depth = depth,
            Single = words.Text.Length == 1,
        };
    }

    private void MathText(ContentPart part, DocxWordsInline words, DocxMathRun run, Setting s, Gathering into)
    {
        var face = Face(run.Look, s);
        var font = MathFace(face);
        var size = Size(run.Look, s);
        var ink = Ink(run.Look);
        var text = words.Text;

        var drawn = new StringBuilder();
        var from = new List<int>();
        var to = new List<int>();
        var codepoints = 0;
        var last = 0;

        void Flush(MathClass kind)
        {
            if (drawn.Length == 0) return;

            into.Add(Words(part, drawn.ToString(), [.. from], [.. to], face, size, ink, kind, codepoints == 1, last));
            drawn.Clear();
            from.Clear();
            to.Clear();
            codepoints = 0;
        }

        for (var at = 0; at < text.Length;)
        {
            var length = char.IsHighSurrogate(text[at]) && at + 1 < text.Length && char.IsLowSurrogate(text[at + 1]) ? 2 : 1;
            var codepoint = length == 2 ? char.ConvertToUtf32(text[at], text[at + 1]) : text[at];
            var written = (words.From[at], words.To[at + length - 1]);
            at += length;

            if (s.InArray && codepoint == '&')
            {
                Flush(MathClass.Ordinary);
                into.Add(new MathSpace { Left = MathClass.None, Right = MathClass.None }, RowMarks.Column);
                continue;
            }

            if (DocxMathCharacters.Invisible(codepoint))
            {
                Flush(MathClass.Ordinary);
                continue;
            }

            var kind = DocxMathCharacters.ClassOf(codepoint);
            if (kind != MathClass.Ordinary) Flush(MathClass.Ordinary);

            var styled = DocxMathCharacters.Styled(codepoint, run.Style.Style, run.Style.Script);
            var drawable = styled == codepoint || (font.Tables is null ? Medium.GlyphAdvance(face, styled, size) > 0 : font.Glyph(styled) != 0);
            var shown = drawable ? styled : codepoint;
            foreach (var unit in char.ConvertFromUtf32(shown))
            {
                drawn.Append(unit);
                from.Add(written.Item1);
                to.Add(written.Item2);
            }

            codepoints++;
            last = shown;

            if (kind != MathClass.Ordinary) Flush(kind);
        }

        Flush(MathClass.Ordinary);
    }

    /// <summary>
    /// Characters a run writes, set in <paramref name="face"/>: as wide as they are set, as tall and deep as their ink reaches, with the
    /// italic correction of the last of them and, for one character, where an accent over it attaches.
    /// </summary>
    private MathWords Words(ContentPart part, string drawn, int[] from, int[] to, LayoutFace face, double size, LayoutInk ink, MathClass kind,
                            bool single, int last)
    {
        var glyphs = Medium.Shape(drawn, face, size, ink);
        var font = MathFace(face);
        var (height, depth) = Reach(font, face, drawn, size, glyphs);
        var glyph = font.Glyph(last);

        return new MathWords(glyphs, part, new LayoutLetters(from, to), ink)
        {
            Width = glyphs.WidthWithSpace,
            Height = height,
            Depth = depth,
            Italic = glyph == 0 ? 0 : font.ItalicCorrection(glyph, size),
            Accent = single && glyph != 0 ? font.TopAccent(glyph, size) : null,
            Left = kind,
            Right = kind,
            Single = single,
        };
    }

    /// <summary>How far the ink of <paramref name="text"/> set in <paramref name="face"/> reaches above and below its baseline — the run's line where no letter's ink can be read.</summary>
    private static (double Height, double Depth) Reach(DocxMathFont font, LayoutFace face, string text, double size, IShapedText glyphs)
    {
        var height = 0.0;
        var depth = 0.0;
        var read = false;

        for (var at = 0; at < text.Length; at++)
        {
            var codepoint = char.IsHighSurrogate(text[at]) && at + 1 < text.Length ? char.ConvertToUtf32(text[at], text[++at]) : text[at];
            if (codepoint == ' ') continue;

            var ink = font.Ink(face, codepoint, size);
            if (ink == default) continue;

            read = true;
            height = Math.Max(height, ink.Height);
            depth = Math.Max(depth, ink.Depth);
        }

        return read || text.Trim().Length == 0 ? (height, depth) : (glyphs.Baseline, glyphs.Height - glyphs.Baseline);
    }

    // ── Faces, sizes and inks ───────────────────────────────────────────────

    /// <summary>The maths face <paramref name="family"/> names — or, where it has no MATH table, the face Word sets formulas in.</summary>
    private DocxMathFont Font(string family)
    {
        if (_fonts.TryGetValue(family, out var known)) return known;

        var font = DocxMathFont.Of(Medium, family);
        if (font.Tables is null && !string.Equals(family, DocxMathSettings.Usual.Font, StringComparison.OrdinalIgnoreCase)
            && Font(DocxMathSettings.Usual.Font) is { Tables: not null } usual)
            font = usual;

        return _fonts[family] = font;
    }

    /// <summary>The face a run's maths is set in: the one its fonts name, where that face sets maths, else the formula's.</summary>
    private LayoutFace Face(DocxRunLook look, Setting s) =>
        types.Family(look.Fonts, DocxScript.Ascii) is { } family && Font(family) is { Tables: not null } own && string.Equals(own.Face.Family, family, StringComparison.OrdinalIgnoreCase)
            ? own.Face
            : s.Font.Face;

    /// <summary>The maths face <paramref name="face"/> is, where it is one this setter has read.</summary>
    private DocxMathFont MathFace(LayoutFace face)
    {
        foreach (var font in _fonts.Values)
            if (ReferenceEquals(font.Face, face)) return font;

        return Font(face.Family);
    }

    /// <summary>The size the marks of <paramref name="s"/> are set at, in device-independent pixels.</summary>
    private static double Size(Setting s) => Size(s.Look, s);

    /// <summary>The size <paramref name="look"/> sets text at in <paramref name="s"/>'s style, in device-independent pixels.</summary>
    private static double Size(DocxRunLook look, Setting s) => DocxUnits.Dip(look.Size ?? DocxTypesetting.UsualSize) * s.Font.ScriptScale(s.Style.Depth);

    /// <summary>The ink <paramref name="look"/> draws in: its colour, or the reader's own where it says none.</summary>
    private LayoutInk Ink(DocxRunLook look) => types.Ink(types.Facts.Theme.Resolved(look.Color) ?? DocxTypesetting.Automatic(null));
}
