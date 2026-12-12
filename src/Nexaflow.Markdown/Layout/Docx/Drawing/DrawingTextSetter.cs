using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Drawing;

/// <summary>
/// How DrawingML text is set where its own properties say nothing (21.1.2.3.2 <c>a:defRPr</c>, a list style's level): its size in points,
/// its colour, its face, whether it is bold or italic, and how its paragraphs are aligned.
/// </summary>
internal sealed record DrawingTextDefaults(double Size, uint Color, string? Face, bool Bold, bool Italic, string Align)
{
    public static DrawingTextDefaults Usual { get; } = new(18, 0xFF000000, null, false, false, "l");
}

/// <summary>
/// Sets DrawingML's own text (21.1.2 <c>a:txBody</c>, <c>c:rich</c>, <c>dsp:txBody</c>) — the text a chart's titles and labels, a diagram's
/// shapes and a shape written in DrawingML hold: its paragraphs broken into lines at the width it is given, each aligned, indented, spaced and
/// bulleted as its properties say, its runs set in their sizes, faces and colours, the whole shrunk where its body asks it to fit. Every
/// <c>a:t</c>'s characters are words standing for what they were written as, so a caret stands among them.
/// </summary>
internal sealed class DrawingTextSetter(DrawingCanvas canvas, DocxTypesetting types)
{
    private ILayoutMedium Medium => canvas.Medium;

    /// <summary>One run as set: what it says, the part its characters stand for, where each is written in it, and how it is set.</summary>
    private sealed record Piece(string Text, ContentPart? Part, int[] From, int[] To, LayoutFace Face, double Size, LayoutInk Ink, bool Underline, bool Strike, double Lift);

    /// <summary>
    /// The text <paramref name="text"/> holds — the part standing for <c>a:txBody</c> or <c>c:rich</c> — set inside <paramref name="width"/> by
    /// <paramref name="height"/> as <paramref name="body"/> says, from <paramref name="defaults"/>; its tree, and how tall the text came to.
    /// </summary>
    public (LayoutTree Tree, double Height) Lay(ContentPart text, double width, double height, DrawingTextBody body, DrawingTextDefaults defaults,
                                               double scale = 1)
    {
        var (left, top, right, bottom) = (DocxUnits.Dip(body.Left), DocxUnits.Dip(body.Top), DocxUnits.Dip(body.Right), DocxUnits.Dip(body.Bottom));
        var room = Math.Max(4, width - left - right);

        // Text asked to fit its shape is set smaller until it does, as Office shrinks it, no smaller than a quarter.
        var (lines, tall) = Lines(text, room, body.Wraps, defaults, scale);
        if (body.Fit == "text" && height > 0)
            for (var shrink = scale; tall > height - top - bottom && shrink > 0.25; shrink -= 0.05)
                (lines, tall) = Lines(text, room, body.Wraps, defaults, shrink);

        var free = height - top - bottom - tall;
        var down = body.Anchor switch
        {
            "ctr" => free / 2,
            "b" => free,
            _ => 0,
        };

        var build = new LayoutBuilder(Medium);
        build.Open(DocxPieceKinds.Drawing, text, stops: LayoutStops.None);

        var y = top + Math.Max(down, 0);
        foreach (var line in lines)
        {
            var shift = line.Align switch
            {
                "ctr" => (room - line.Width - line.Start) / 2,
                "r" => room - line.Width - line.Start,
                _ => 0,
            };

            foreach (var (piece, x) in line.Pieces)
            {
                var glyphs = Medium.Shape(piece.Text, piece.Face, piece.Size, piece.Ink);
                var at = new LayoutPoint(left + line.Start + shift + x, y + line.Baseline - glyphs.Baseline - piece.Lift);

                build.Open(DocxPieceKinds.Words, piece.Part, at, piece.Part is null ? LayoutStops.None : LayoutStops.Both);
                build.Draw(new TextMark(glyphs, default, piece.Ink));
                if (piece.Part is not null) build.Words(new LayoutWords(glyphs, default, Maps: true, Writes: false, new LayoutLetters(piece.From, piece.To)));
                if (piece.Underline) build.Draw(new RuleMark(new LayoutRect(0, glyphs.Baseline + (piece.Size * 0.1), glyphs.Width, Math.Max(piece.Size / 16, 0.75)), piece.Ink));
                if (piece.Strike) build.Draw(new RuleMark(new LayoutRect(0, glyphs.Baseline - (piece.Size * 0.28), glyphs.Width, Math.Max(piece.Size / 18, 0.75)), piece.Ink));
                build.Close();
            }

            y += line.Height;
        }

        build.Covers(new LayoutRect(0, 0, width, Math.Max(height, y + bottom)));
        build.Close();
        return (build.Seal(), tall + top + bottom);
    }

    /// <summary>A line as set: where it starts, how wide its pieces reach, how tall it is and where its baseline is, and how it is aligned.</summary>
    private sealed record Line(List<(Piece Piece, double X)> Pieces, double Start, double Width, double Height, double Baseline, string Align);

    private (List<Line> Lines, double Height) Lines(ContentPart text, double room, bool wraps, DrawingTextDefaults defaults, double scale)
    {
        var lines = new List<Line>();
        var tall = 0.0;
        var list = text.Children.FirstOrDefault(part => part.Node is DocxElement { Space: DocxSpaces.A, Local: "lstStyle" })?.Node as DocxElement;
        var numbers = new Dictionary<int, int>();

        foreach (var paragraph in text.Children)
        {
            if (paragraph.Node is not DocxElement { Space: DocxSpaces.A, Local: "p" } element) continue;

            var properties = element.Child(DocxSpaces.A, "pPr");
            var level = DocxValues.Integer(properties?.Attribute("lvl")) ?? 0;
            var levelStyle = list?.Child(DocxSpaces.A, $"lvl{level + 1}pPr");
            var align = properties?.Attribute("algn") ?? levelStyle?.Attribute("algn") ?? defaults.Align;
            var margin = DocxUnits.Dip(DocxValues.Emu(properties?.Attribute("marL") ?? levelStyle?.Attribute("marL")) ?? 0);
            var indent = DocxUnits.Dip(DocxValues.Emu(properties?.Attribute("indent") ?? levelStyle?.Attribute("indent")) ?? 0);
            var levelRun = levelStyle?.Child(DocxSpaces.A, "defRPr") ?? properties?.Child(DocxSpaces.A, "defRPr");

            var pieces = new List<Piece>();
            foreach (var run in paragraph.Children)
            {
                if (run.Node is not DocxElement { Space: DocxSpaces.A } member) continue;

                switch (member.Local)
                {
                    case "r" or "fld":
                        if (run.Children.FirstOrDefault(part => part.Node is DocxElement { Space: DocxSpaces.A, Local: "t" }) is { } t)
                            pieces.Add(Run(t, member.Child(DocxSpaces.A, "rPr"), levelRun, defaults, scale));
                        break;

                    case "br":
                        pieces.Add(Run(null, member.Child(DocxSpaces.A, "rPr"), levelRun, defaults, scale) with { Text = "\n" });
                        break;
                }
            }

            // A bullet or a number before the paragraph's first line, where its properties ask for one.
            var bullet = Bullet(properties ?? levelStyle, levelStyle, level, numbers, pieces.FirstOrDefault(), defaults, scale);
            var end = Run(null, properties?.Child(DocxSpaces.A, "endParaRPr"), levelRun, defaults, scale);

            var spacing = Spacing(properties?.Child(DocxSpaces.A, "lnSpc") ?? levelStyle?.Child(DocxSpaces.A, "lnSpc"));
            var before = Points(properties?.Child(DocxSpaces.A, "spcBef") ?? levelStyle?.Child(DocxSpaces.A, "spcBef"), pieces.FirstOrDefault()?.Size ?? end.Size);
            var after = Points(properties?.Child(DocxSpaces.A, "spcAft") ?? levelStyle?.Child(DocxSpaces.A, "spcAft"), pieces.FirstOrDefault()?.Size ?? end.Size);

            // The room before a paragraph stands below the line before it — or, for the first, above its own first line.
            var set = Broken(pieces, end, bullet, room, margin, indent, wraps, align, spacing);
            if (lines.Count > 0) lines[^1] = lines[^1] with { Height = lines[^1].Height + before };
            else if (set.Count > 0) set[0] = set[0] with { Baseline = set[0].Baseline + before, Height = set[0].Height + before };

            lines.AddRange(set);
            if (lines.Count > 0) lines[^1] = lines[^1] with { Height = lines[^1].Height + after };
        }

        foreach (var line in lines) tall += line.Height;
        return (lines, tall);
    }

    /// <summary>A run (<c>a:r</c>'s <c>a:t</c>) set as its properties say, over its level's and the defaults.</summary>
    private Piece Run(ContentPart? t, DocxElement? properties, DocxElement? level, DrawingTextDefaults defaults, double scale)
    {
        string Said(string attribute) => properties?.Attribute(attribute) ?? level?.Attribute(attribute) ?? string.Empty;

        var points = (DocxValues.Number(properties?.Attribute("sz") ?? level?.Attribute("sz")) / 100 ?? defaults.Size) * scale;
        var bold = Said("b") is "1" or "true" || (Said("b").Length == 0 && defaults.Bold);
        var italic = Said("i") is "1" or "true" || (Said("i").Length == 0 && defaults.Italic);

        var latin = properties?.Child(DocxSpaces.A, "latin")?.Attribute("typeface") ?? level?.Child(DocxSpaces.A, "latin")?.Attribute("typeface") ?? defaults.Face;
        var family = latin is { Length: > 0 } && latin.StartsWith('+') ? canvas.Theme.Face(latin) : latin;
        var face = Medium.Face(family ?? canvas.Theme.Face("+mn-lt") ?? DocxTypesetting.UsualFace, bold ? 700 : 400, italic);

        var colour = DrawingFill.In(properties) is DrawingSolidFill { Color: { } own } ? own.Resolve(canvas.Scheme)
                   : DrawingFill.In(level) is DrawingSolidFill { Color: { } levelled } ? levelled.Resolve(canvas.Scheme)
                   : null;

        var size = DocxUnits.Dip(points);
        var baseline = DocxValues.Number(Said("baseline")) / 100000 ?? 0;
        if (baseline != 0) size *= 2.0 / 3;

        var (text, from, to) = Words(t);
        return new Piece(text, t, from, to, face, size, types.Ink(colour ?? defaults.Color), Said("u") is { Length: > 0 } underline && underline != "none",
            Said("strike") is "sngStrike" or "dblStrike", DocxUnits.Dip(points) * baseline);
    }

    /// <summary>An <c>a:t</c>'s characters as drawn, each with where it is written in the element.</summary>
    private static (string Text, int[] From, int[] To) Words(ContentPart? t)
    {
        if (t is null) return (string.Empty, [], []);

        var text = new System.Text.StringBuilder();
        var from = new List<int>();
        var to = new List<int>();
        foreach (var piece in t.Children)
        {
            var at = piece.Start - t.Start;
            if (piece.Kind == DocxKinds.Text)
                for (var index = 0; index < piece.Node.Text.Length; index++)
                {
                    text.Append(piece.Node.Text[index]);
                    from.Add(at + index);
                    to.Add(at + index + 1);
                }
            else if (piece.Kind == DocxKinds.Reference && DocxMarkup.Decoded(piece.Node.Text) is { } decoded)
                foreach (var c in decoded)
                {
                    text.Append(c);
                    from.Add(at);
                    to.Add(at + piece.Length);
                }
        }

        return (text.ToString(), [.. from], [.. to]);
    }

    /// <summary>The bullet or number a paragraph's properties ask for, set in the first run's look, or null.</summary>
    private Piece? Bullet(DocxElement? properties, DocxElement? level, int depth, Dictionary<int, int> numbers, Piece? first, DrawingTextDefaults defaults, double scale)
    {
        if (properties?.Child(DocxSpaces.A, "buNone") is not null || first is null) return null;

        var character = properties?.Child(DocxSpaces.A, "buChar")?.Attribute("char") ?? level?.Child(DocxSpaces.A, "buChar")?.Attribute("char");
        var auto = properties?.Child(DocxSpaces.A, "buAutoNum") ?? level?.Child(DocxSpaces.A, "buAutoNum");
        if (character is null && auto is null)
        {
            numbers.Remove(depth);
            return null;
        }

        string said;
        if (auto is not null)
        {
            var start = DocxValues.Integer(auto.Attribute("startAt")) ?? 1;
            numbers[depth] = numbers.TryGetValue(depth, out var was) ? was + 1 : start;
            said = AutoNumbered(auto.Attribute("type") ?? "arabicPeriod", numbers[depth]);
        }
        else said = character!;

        var font = properties?.Child(DocxSpaces.A, "buFont")?.Attribute("typeface") ?? level?.Child(DocxSpaces.A, "buFont")?.Attribute("typeface");
        var face = font is { Length: > 0 } ? Medium.Face(font.StartsWith('+') ? canvas.Theme.Face(font) ?? font : font) : first.Face;
        return first with { Text = said + " ", Part = null, From = [], To = [], Face = face };
    }

    /// <summary>A number written as DrawingML's automatic numbering scheme <paramref name="scheme"/> writes it — <c>arabicPeriod</c> 1., <c>romanLcParenR</c> i).</summary>
    private static string AutoNumbered(string scheme, int number)
    {
        var written = scheme switch
        {
            _ when scheme.StartsWith("romanUc", StringComparison.Ordinal) => DocxNumbering.Written(number, "upperRoman"),
            _ when scheme.StartsWith("romanLc", StringComparison.Ordinal) => DocxNumbering.Written(number, "lowerRoman"),
            _ when scheme.StartsWith("alphaUc", StringComparison.Ordinal) => DocxNumbering.Written(number, "upperLetter"),
            _ when scheme.StartsWith("alphaLc", StringComparison.Ordinal) => DocxNumbering.Written(number, "lowerLetter"),
            _ => DocxNumbering.Written(number, "decimal"),
        };

        return scheme.EndsWith("ParenBoth", StringComparison.Ordinal) ? $"({written})"
             : scheme.EndsWith("ParenR", StringComparison.Ordinal) ? $"{written})"
             : scheme.EndsWith("Period", StringComparison.Ordinal) ? $"{written}."
             : scheme.EndsWith("Plain", StringComparison.Ordinal) ? written
             : $"{written}.";
    }

    /// <summary>Line spacing (<c>a:lnSpc</c>): a share of single spacing, or points exactly; null for single.</summary>
    private static (double? Share, double? Points) Spacing(DocxElement? spacing) =>
        spacing?.Child(DocxSpaces.A, "spcPct") is { } share ? ((DocxValues.Number(share.Attribute("val")) ?? 100000) / 100000, null)
        : spacing?.Child(DocxSpaces.A, "spcPts") is { } points ? (null, (DocxValues.Number(points.Attribute("val")) ?? 0) / 100)
        : (null, null);

    /// <summary>Space before or after a paragraph (<c>a:spcBef</c>, <c>a:spcAft</c>), in device-independent pixels — a share of a line of <paramref name="size"/> where it gives one.</summary>
    private static double Points(DocxElement? space, double size) =>
        space?.Child(DocxSpaces.A, "spcPts") is { } points ? DocxUnits.Dip((DocxValues.Number(points.Attribute("val")) ?? 0) / 100)
        : space?.Child(DocxSpaces.A, "spcPct") is { } share ? size * 1.2 * (DocxValues.Number(share.Attribute("val")) ?? 0) / 100000
        : 0;

    /// <summary>A paragraph's pieces broken into lines of <paramref name="room"/>: after a space, or anywhere a word is wider than a line.</summary>
    private List<Line> Broken(List<Piece> pieces, Piece end, Piece? bullet, double room, double margin, double indent, bool wraps, string align,
                              (double? Share, double? Points) spacing)
    {
        var lines = new List<Line>();
        var current = new List<(Piece, double)>();
        var x = 0.0;
        var start = margin + indent;

        void Finish(Piece fallback)
        {
            var (above, below) = (0.0, 0.0);
            foreach (var (piece, _) in current.DefaultIfEmpty((fallback, 0)))
            {
                var metrics = Medium.Shape(" ", piece.Face, piece.Size, piece.Ink);
                above = Math.Max(above, metrics.Baseline + piece.Lift);
                below = Math.Max(below, metrics.Height - metrics.Baseline);
            }

            var natural = above + below;
            var height = spacing.Points is { } exact ? DocxUnits.Dip(exact) : natural * (spacing.Share ?? 1);
            lines.Add(new Line(current, start, x, height, above + ((height - natural) * 0.8), align));
            current = [];
            x = 0;
            start = margin;
        }

        if (bullet is not null)
        {
            var width = Medium.Measuring(bullet.Face, bullet.Size).Of(bullet.Text).Advance;
            current.Add((bullet, 0));
            x = Math.Max(width, -indent);
        }

        foreach (var piece in pieces)
        {
            if (piece.Text == "\n")
            {
                Finish(piece);
                continue;
            }

            var measure = Medium.Measuring(piece.Face, piece.Size);
            var at = 0;
            while (at < piece.Text.Length)
            {
                var stop = at;
                while (stop < piece.Text.Length && piece.Text[stop] != ' ') stop++;
                while (stop < piece.Text.Length && piece.Text[stop] == ' ') stop++;

                var word = piece.Text[at..stop];
                var (width, advance) = measure.Of(word);
                if (wraps && x + width > room - start + margin && current.Count > (bullet is not null && lines.Count == 0 ? 1 : 0)) Finish(piece);

                current.Add((piece with { Text = word, From = piece.From[at..stop], To = piece.To[at..stop] }, x));
                x += advance;
                at = stop;
            }
        }

        if (current.Count > 0 || lines.Count == 0) Finish(end);
        return lines;
    }
}
