using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

public sealed partial class OdtBuilder
{
    /// <summary>The colours tracked changes are drawn in: what was put in, and what was taken out.</summary>
    private const uint InsertedInk = 0xFF1E6FD9;

    private const uint DeletedInk = 0xFFC62828;

    /// <summary>A stretch of a line set as one: its run, the part it is drawn from, its letters set, and where along the line it stands.</summary>
    private sealed record Group(Run Run, ISourcePart Part, IShapedText? Glyphs, double Width, double Advance)
    {
        public double X { get; set; }

        /// <summary>The hyphen drawn after it where its line breaks a word hyphenated, already counted in its width.</summary>
        public IShapedText? Hyphen { get; init; }

        /// <summary>How far down from the line's baseline it is set: up for a superscript.</summary>
        public double Drop { get; init; }
    }

    /// <summary>
    /// The lines of a paragraph as slices: each line as tall as its tallest letters by the paragraph's line height — measured from the faces
    /// its runs are set in, so nothing is shaped to know it — and its tree laid only when the page it lands on is laid: its runs set in their
    /// faces, its tabs reaching their stops, its words set to its alignment, its share of the paragraph's box drawn with it.
    /// </summary>
    private List<OdtSlice> Set(ContentPart paragraph, OdtParagraphLook look, List<Run> runs, List<Line> lines, double width, double indent,
                               double inset, double outset, double right, List<Anchored> anchored)
    {
        var k = K;
        var box = look.Box;
        var origin = indent + inset;
        var slices = new List<OdtSlice>(lines.Count);
        var bottom = 0.0;

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index];
            var last = index == lines.Count - 1;
            var first = index == 0;

            var (ascent, descent) = Metrics(line, runs, look);
            var natural = ascent + descent;

            var (height, baseline) = look.LineHeight.Kind switch
            {
                OdtLineHeightKind.Exact => (look.LineHeight.Value * k, (look.LineHeight.Value * k) - descent),
                OdtLineHeightKind.AtLeast => (Math.Max(natural, look.LineHeight.Value * k), ascent),
                OdtLineHeightKind.Leading => (natural + (look.LineHeight.Value * k), ascent),
                _ => (natural * look.LineHeight.Value, ascent),
            };

            // Lines a frame lets no text beside start below it.
            var gap = Math.Max(0, line.Top - bottom);
            var top = gap + (first ? ((box.BorderTop?.Width ?? 0) + box.PaddingTop) * k : 0);
            var below = last ? ((box.BorderBottom?.Width ?? 0) + box.PaddingBottom) * k : 0;
            var whole = top + height + below;

            // What goes where the line goes — the notes it cites, the frames anchored in it — is known from what was measured.
            List<OdtSlice>? notes = null;
            List<OdtFloat>? floats = null;

            foreach (var piece in line.Pieces)
            {
                var run = runs[piece.Run];
                if (run.Notes is { } cited && !(notes?.Contains(cited[0]) ?? false)) (notes ??= []).AddRange(cited);

                if (run.Floats is { } own)
                    foreach (var drift in own)
                        (floats ??= []).Add(drift.OnPage ? drift : drift with { X = drift.X + origin + piece.X, Y = drift.Y + top });
            }

            if (first)
                foreach (var (drift, _) in anchored.Where(each => each.Drift.OnPage))
                    (floats ??= []).Add(drift);

            // The last line stands tall enough that no frame anchored in the paragraph reaches into what follows it.
            if (last)
            {
                var reaches = anchored.Where(each => !each.Drift.OnPage && each.Wrap != "run-through").Select(each => each.Drift.Y + each.Drift.Height).DefaultIfEmpty(0).Max();
                whole = Math.Max(whole, reaches - bottom);
            }

            var drawn = whole;
            slices.Add(new OdtSlice(() => Drawn(paragraph, look, runs, line, last, first, origin, width, indent, right, gap, top, baseline, drawn, anchored), whole)
            {
                Notes = notes,
                Floats = floats,
                Source = (paragraph.Start, paragraph.End),
            });

            bottom += whole;
        }

        return slices;
    }

    /// <summary>
    /// One line of a paragraph laid: its share of the paragraph's box, its runs set and placed along it standing on <paramref name="baseline"/>,
    /// a caret's place where it holds nothing, and — on the first line — the frames anchored in the paragraph.
    /// </summary>
    private LayoutTree Drawn(ContentPart paragraph, OdtParagraphLook look, List<Run> runs, Line line, bool last, bool first, double origin,
                             double width, double indent, double right, double gap, double top, double baseline, double whole,
                             List<Anchored> anchored)
    {
        var groups = Groups(line, runs, look, last);
        Placed(groups, line, look, last, origin);

        var into = new LayoutBuilder(Medium);
        // A line keeps the picture it is painted as, as a block of prose does: a slice kept from one laying to the next is the same tree, so a keystroke
        // repaints the lines it laid and draws the rest as they were recorded, rather than every letter on the screen again.
        into.Open(OdtPieceKinds.Line, paragraph, stops: LayoutStops.None, paints: new LayoutPaint(Kept: new LayoutKept()));

        Boxed(into, look.Box, indent, width - right, gap, whole - gap, first, last);

        foreach (var group in groups) Drawn(into, group, top + baseline, behind: look.Box.Background);

        if (groups.Count == 0) Caret(into, paragraph, origin + line.Start, top, look);

        if (first)
            foreach (var (drift, _) in anchored)
                if (!drift.OnPage) into.Graft(drift.Tree, new LayoutPoint(drift.X, drift.Y));

        into.Close();
        return into.Seal();
    }

    // ── Setting a line's runs ───────────────────────────────────────────────

    /// <summary>The line's pieces set as groups: each run's stretch on the line one group — or, on a justified line, each word one.</summary>
    private List<Group> Groups(Line line, List<Run> runs, OdtParagraphLook look, bool last)
    {
        var groups = new List<Group>();
        var justified = (last || line.Broken ? look.LastAlign : look.Align) == OdtAlign.Justified;

        for (var at = 0; at < line.Pieces.Count;)
        {
            var (index, start, end, _) = line.Pieces[at++];
            var run = runs[index];

            if (run.Kind == RunKind.Break) continue;

            if (run.Kind == RunKind.Tab)
            {
                groups.Add(new Group(run, run.Part, null, 0, 0));
                continue;
            }

            if (run.Kind == RunKind.Inset)
            {
                groups.Add(new Group(run, run.Part, null, run.InsetWidth, run.InsetWidth));
                continue;
            }

            // A justified line's words each stand apart, so the room between them can widen; any other line sets a run's stretch whole.
            if (!justified && run.Look.LetterSpacing == 0)
                while (at < line.Pieces.Count && line.Pieces[at].Run == index && line.Pieces[at].Start == end) end = line.Pieces[at++].End;

            if (run.Look.LetterSpacing != 0)
            {
                for (var letter = start; letter < end; letter++) groups.Add(SetGroup(run, letter, letter + 1));
                continue;
            }

            groups.Add(SetGroup(run, start, end));
        }

        // A line breaking a word hyphenated ends with its hyphen, as wide as the last of its words grows by.
        if (line.Hyphen is { } ended && groups.Count > 0 && groups[^1] is { Glyphs: not null } before)
        {
            var hyphen = Hyphen(ended);
            var wide = hyphen.Width * ended.Widen;
            groups[^1] = before with { Width = before.Width + wide, Advance = before.Advance + wide, Hyphen = hyphen, X = before.X };
        }

        return groups;
    }

    /// <summary>The hyphen a line set in <paramref name="look"/> ends with when it breaks a word — shaped once for each look.</summary>
    private IShapedText Hyphen(OdtRunLook look)
    {
        if (_hyphens.TryGetValue(look, out var known)) return known;

        return _hyphens[look] = Medium.Shape("-", Face(look), Size(look), Inked(look, look.Wash));
    }

    private readonly Dictionary<OdtRunLook, IShapedText> _hyphens = [];

    /// <summary>A run's characters from <paramref name="start"/> to <paramref name="end"/>, set in its face.</summary>
    private Group SetGroup(Run run, int start, int end)
    {
        var text = run.Field is { } field && _fields is { } page ? field.Said(page.Number, page.Count)
            : start == 0 && end == run.Text.Length ? run.Text
            : run.Text[start..end];
        var look = run.Look;
        var ink = run.Marking switch
        {
            Marking.Inserted => Ink(InsertedInk),
            Marking.Deleted => Ink(DeletedInk),
            _ => Inked(look, look.Wash),
        };

        var lines = (look.Underline is OdtLine.None || look.RulesUnderline ? TextLines.None : look.Underline == OdtLine.Dotted ? TextLines.Dotted : TextLines.Under)
                    | (look.Strike is OdtLine.None || look.StrikeWith is not null ? TextLines.None : TextLines.Through)
                    | (run.Marking == Marking.Inserted ? TextLines.Under : TextLines.None)
                    | (run.Marking == Marking.Deleted ? TextLines.Through : TextLines.None);

        var glyphs = Medium.Shape(text, Face(look), Size(look), ink, lines, look.Underline == OdtLine.Dotted ? ink : null);
        var spacing = look.LetterSpacing * K;
        var part = !run.Maps || (start == 0 && end == run.Text.Length) ? run.Part : new PartSlice(run.Part, start, end - start);

        return new Group(run, part, glyphs, (glyphs.Width * look.Widen) + spacing, (glyphs.WidthWithSpace * look.Widen) + spacing)
        {
            Drop = -look.Raise * look.Size * K,
        };
    }

    /// <summary>
    /// How far above and below its baseline a line reaches: each run's face at its size, raised or lowered as it is set, and each box standing
    /// in it — an empty line its paragraph's own face. Said from the faces alone, so a line's height is known before anything on it is shaped.
    /// </summary>
    private (double Ascent, double Descent) Metrics(Line line, List<Run> runs, OdtParagraphLook look)
    {
        var (ascent, descent) = (0.0, 0.0);
        var any = false;

        foreach (var piece in line.Pieces)
        {
            var run = runs[piece.Run];

            switch (run.Kind)
            {
                case RunKind.Break:
                    continue;

                case RunKind.Inset:
                    ascent = Math.Max(ascent, run.InsetBaseline);
                    descent = Math.Max(descent, run.InsetHeight - run.InsetBaseline);
                    any = true;
                    continue;
            }

            var (baseline, height) = FaceMetrics(run.Look);
            var drop = -run.Look.Raise * run.Look.Size * K;

            ascent = Math.Max(ascent, baseline - drop);
            descent = Math.Max(descent, height - baseline + drop);
            any = true;
        }

        if (!any || ascent + descent <= 0)
        {
            var (baseline, height) = FaceMetrics(look.Run);
            ascent = Math.Max(ascent, baseline);
            descent = Math.Max(descent, height - baseline);
        }

        return (ascent, descent);
    }

    private readonly Dictionary<(LayoutFace Face, double Size), (double Baseline, double Height)> _faceMetrics = [];

    /// <summary>How far down a line of <paramref name="run"/>'s face its baseline stands, and how tall the line is — set once for each face and size.</summary>
    private (double Baseline, double Height) FaceMetrics(OdtRunLook run)
    {
        var key = (Face(run), Size(run));
        if (_faceMetrics.TryGetValue(key, out var known)) return known;

        var space = Medium.Shape(" ", key.Item1, key.Item2, Ink(Black));
        return _faceMetrics[key] = (space.Baseline, space.Height);
    }

    /// <summary>
    /// Where each group stands along its line: one after another from the line's start, each tab reaching its stop as its kind says — the words
    /// after a right stop ending at it, a centred one's centred on it, a decimal one's decimal point on it — and the line set to its alignment.
    /// </summary>
    private void Placed(List<Group> groups, Line line, OdtParagraphLook look, bool last, double origin)
    {
        var x = line.Start;
        var tab = 0;

        for (var at = 0; at < groups.Count; at++)
        {
            var group = groups[at];

            if (group.Run.Kind == RunKind.Tab)
            {
                var set = tab < line.Tabs.Count ? line.Tabs[tab++] : null;
                var stop = set?.Stop ?? x;

                var following = 0.0;
                var toDecimal = 0.0;
                var foundDecimal = false;

                for (var after = at + 1; after < groups.Count && groups[after].Run.Kind != RunKind.Tab; after++)
                {
                    var next = groups[after];
                    following += next.Advance;

                    if (set?.Kind == OdtTabKind.Decimal && !foundDecimal && next.Glyphs is { } glyphs)
                    {
                        var point = glyphs.Text.IndexOf(set.Decimal);
                        if (point >= 0)
                        {
                            toDecimal += point == 0 ? 0 : Medium.Shape(glyphs.Text[..point], Face(next.Run.Look), Size(next.Run.Look), Ink(Black)).WidthWithSpace;
                            foundDecimal = true;
                        }
                        else toDecimal += next.Advance;
                    }
                }

                var reach = set?.Kind switch
                {
                    OdtTabKind.Right => stop - following,
                    OdtTabKind.Centre => stop - (following / 2),
                    OdtTabKind.Decimal => stop - (foundDecimal ? toDecimal : following),
                    _ => stop,
                };

                var advance = Math.Max(0, reach - x);
                groups[at] = group with { Width = advance, Advance = advance, Run = group.Run with { Text = set?.Leader ?? string.Empty } };
                groups[at].X = origin + x;
                x += advance;
                continue;
            }

            group.X = origin + x;
            x += group.Advance;
        }

        if (groups.Count == 0) return;

        var align = last || line.Broken ? look.LastAlign == OdtAlign.Justified && !last ? OdtAlign.Justified : Lasting(look) : look.Align;
        var used = groups[^1].X - origin + groups[^1].Width - line.Start;
        var left = Math.Max(line.Room - used, 0);

        switch (align)
        {
            case OdtAlign.Centre: Shift(left / 2); break;
            case OdtAlign.End: Shift(left); break;

            case OdtAlign.Justified when !last && !line.Broken && line.Tabs.Count == 0:
            {
                var spaces = 0;
                for (var at = 0; at < groups.Count - 1; at++)
                    if (groups[at].Glyphs is { Text.Length: > 0 } words && char.IsWhiteSpace(words.Text[^1])) spaces++;

                if (spaces == 0) break;

                var widen = left / spaces;
                var by = 0.0;

                for (var at = 0; at < groups.Count; at++)
                {
                    groups[at].X += by;
                    if (at < groups.Count - 1 && groups[at].Glyphs is { Text.Length: > 0 } words && char.IsWhiteSpace(words.Text[^1])) by += widen;
                }

                break;
            }
        }

        void Shift(double by)
        {
            foreach (var group in groups) group.X += by;
        }
    }

    /// <summary>How a paragraph's last line is set: as its last line is set where it says, and otherwise as its other lines — but never justified.</summary>
    private static OdtAlign Lasting(OdtParagraphLook look) =>
        look.LastAlign != OdtAlign.Start ? look.LastAlign : look.Align == OdtAlign.Justified ? OdtAlign.Start : look.Align;

    // ── Drawing a line ──────────────────────────────────────────────────────

    /// <summary>One group drawn on its line, standing on <paramref name="baseline"/>: its wash, its letters, its leader, its box.</summary>
    private void Drawn(LayoutBuilder into, Group group, double baseline, uint? behind)
    {
        var run = group.Run;

        if (run.Kind == RunKind.Tab)
        {
            // A tab the text holds is a place the caret stands either side of, as at a letter; one a list or a note sets has no place of its own.
            var written = run.Part is ContentPart { Node: OdtElementNode element } && element.Is(OdtNames.Text.Tab);
            into.Open(OdtPieceKinds.Tab, run.Part, new LayoutPoint(group.X, baseline - (Size(run.Look) * 0.8)), written ? LayoutStops.Both : LayoutStops.None);
            into.Covers(new LayoutRect(0, 0, Math.Max(group.Width, 0), Size(run.Look)));

            if (run.Text.Length > 0 && group.Width > 0)
            {
                var leader = Medium.Shape(run.Text, Face(run.Look), Size(run.Look), Inked(run.Look, behind));
                var count = (int)Math.Floor(group.Width / Math.Max(leader.WidthWithSpace, 0.5));

                if (count > 1)
                {
                    var filled = Medium.Shape(string.Concat(Enumerable.Repeat(run.Text, count - 1)), Face(run.Look), Size(run.Look), Inked(run.Look, behind));
                    into.Draw(new TextMark(filled, new LayoutPoint(group.Width - filled.Width, (Size(run.Look) * 0.8) - filled.Baseline), Inked(run.Look, behind)));
                }
            }

            into.Close();
            return;
        }

        if (run.Kind == RunKind.Inset)
        {
            into.Open(OdtPieceKinds.Box, run.Part, new LayoutPoint(group.X, baseline - run.InsetBaseline));
            into.Graft(run.Inset!, default);
            into.Close();
            return;
        }

        if (group.Glyphs is not { } glyphs) return;

        var top = baseline + group.Drop - glyphs.Baseline;

        if (run.Look.Wash is { } wash)
        {
            into.Open(OdtPieceKinds.Box, stops: LayoutStops.None);
            into.Draw(new WashMark(new LayoutRect(group.X, top, glyphs.WidthWithSpace, glyphs.Height), Ink(wash)));
            into.Close();
        }

        var ink = run.Marking switch
        {
            Marking.Inserted => Ink(InsertedInk),
            Marking.Deleted => Ink(DeletedInk),
            _ => Inked(run.Look, run.Look.Wash ?? behind),
        };

        if (run.Look.StrikeWith is { } struck) Overstruck(into, run.Look, struck, glyphs, new LayoutPoint(group.X, top), ink);
        Ruled(into, run.Look, glyphs, group.X, top, ink);

        if (run.Link is null && run.Tip is null)
        {
            Lettered(into, glyphs, new LayoutPoint(group.X, top), group.Part, run.Maps, ink, run.Look.Widen);
        }
        else
        {
            into.Open(OdtPieceKinds.Box, group.Part, new LayoutPoint(group.X, top));
            if (run.Link is { } href) into.Links(href, href);
            if (run.Tip is { } tip) into.Tip(tip);

            Lettered(into, glyphs, default, group.Part, run.Maps, ink, run.Look.Widen);
            into.Close();
        }

        // The hyphen a line breaking the word ends with, after its letters — drawn, not written: nothing in the document stands for it.
        if (group.Hyphen is { } hyphen)
        {
            into.Open(OdtPieceKinds.Words, at: new LayoutPoint(group.X + (glyphs.Width * run.Look.Widen), top + glyphs.Baseline - hyphen.Baseline), stops: LayoutStops.None);
            into.Draw(new TextMark(hyphen, default, ink));
            into.Close();
        }
    }

    /// <summary>
    /// Words struck through with a character: the character written over every letter of <paramref name="glyphs"/>, in their face and size, as
    /// many times as they have letters and spread across them.
    /// </summary>
    private void Overstruck(LayoutBuilder into, OdtRunLook look, string struck, IShapedText glyphs, LayoutPoint at, LayoutInk ink)
    {
        var letters = glyphs.Text.Count(letter => !char.IsWhiteSpace(letter));
        if (letters == 0 || glyphs.Width <= 0) return;

        var marks = Medium.Shape(string.Concat(Enumerable.Repeat(struck, letters)), Face(look), Size(look), ink);
        if (marks.Width <= 0) return;

        var widen = glyphs.Width / marks.Width;
        var paint = new LayoutPaint([Medium.Turn(new LayoutMatrix(widen, 0, 0, 1, at.X - (at.X * widen), 0))]);

        into.Open(OdtPieceKinds.Box, stops: LayoutStops.None, paints: paint);
        into.Draw(new TextMark(marks, new LayoutPoint(at.X, at.Y + glyphs.Baseline - marks.Baseline), ink));
        into.Close();
    }

    /// <summary>
    /// The lines over and under words the letters are not set with: an overline, and an underline coloured apart from them, doubled, dashed or
    /// waved — each in its own colour, or the words'.
    /// </summary>
    private void Ruled(LayoutBuilder into, OdtRunLook look, IShapedText glyphs, double x, double top, LayoutInk ink)
    {
        if (!look.RulesUnderline && look.Overline == OdtLine.None) return;

        var size = Size(look);
    // Through the spaces between words as well as the words, as a line under or over text runs on.
        var width = glyphs.WidthWithSpace * look.Widen;
        var thick = Math.Max(size / 16, 0.75);
        var baseline = top + glyphs.Baseline;

        if (look.RulesUnderline) Rule(into, look.Underline, look.UnderlineColour is { } under ? Ink(under) : ink, x, width, baseline + (size * 0.12), thick);
        if (look.Overline != OdtLine.None) Rule(into, look.Overline, look.OverlineColour is { } over ? Ink(over) : ink, x, width, baseline - (size * 0.8), thick);
    }

    /// <summary>One line across <paramref name="width"/> at <paramref name="y"/>, drawn as <paramref name="kind"/> says: solid, doubled, dotted, dashed or waved.</summary>
    private void Rule(LayoutBuilder into, OdtLine kind, LayoutInk ink, double x, double width, double y, double thick)
    {
        if (width <= 0) return;

        LayoutShape shape;
        if (kind == OdtLine.Wave)
        {
            // Up and down, a period every four strokes wide.
            var wave = Medium.Outline();
            wave.Begin(new LayoutPoint(x, y), filled: false, closed: false);
            var step = thick * 2;
            for (var (along, up) = (x + step, true); along < x + width + step; along += step, up = !up)
                wave.LineTo(new LayoutPoint(Math.Min(along, x + width), y + (up ? -thick : thick)));
            shape = wave.Close();
        }
        else
        {
            shape = Medium.Line(new LayoutPoint(x, y), new LayoutPoint(x + width, y));
        }

        var stroke = kind switch
        {
            OdtLine.Dotted => Medium.Stroke(ink, thick, [1, 1]),
            OdtLine.Dashed => Medium.Stroke(ink, thick, [4, 2]),
            _ => Medium.Stroke(ink, thick),
        };

        into.Draw(new GeometryMark(shape, null, stroke));
        if (kind == OdtLine.Double) into.Draw(new GeometryMark(Medium.Line(new LayoutPoint(x, y + (thick * 2)), new LayoutPoint(x + width, y + (thick * 2))), null, stroke));
    }

    /// <summary>
    /// Letters set at <paramref name="at"/> as one run with a place between any two of them — set as wide as their face makes them, or, where the
    /// writer scaled them across (<c>style:text-scale</c>), drawn through that scale, the run standing in the letters as drawn.
    /// </summary>
    private void Lettered(LayoutBuilder into, IShapedText glyphs, LayoutPoint at, ISourcePart part, bool maps, LayoutInk ink, double widen)
    {
        if (widen == 1)
        {
            LayoutText.Words(into, glyphs, at, double.PositiveInfinity, LayoutAlign.Left, part, OdtPieceKinds.Words, maps: maps, writes: !maps, ink: ink);
            return;
        }

        glyphs.Bound(double.PositiveInfinity, LayoutAlign.Left);

        var scale = new LayoutPaint([Medium.Turn(LayoutMatrix.Scaling(widen, 1))]);
        var letters = new LayoutRect(0, 0, glyphs.Width, glyphs.Height);

        into.Open(OdtPieceKinds.Words, part, at, LayoutStops.Both, gathers: false, paints: scale);
        into.Draw(new TextMark(glyphs, default, ink));
        into.Words(new LayoutWords(glyphs, default, maps, !maps));
        into.Covers(LayoutRect.Transform(letters, scale.Turn![0].Matrix));
        into.Occupies(Medium.Rectangle(LayoutRect.Transform(letters, scale.Turn![0].Matrix)));
        into.Close();
    }

    /// <summary>Where the caret stands in a paragraph with nothing in it: just inside it, a letter tall.</summary>
    private void Caret(LayoutBuilder into, ContentPart paragraph, double x, double top, OdtParagraphLook look)
    {
        var glyphs = Medium.Shape(" ", Face(look.Run), Size(look.Run), Ink(Black));
        LayoutText.Words(into, glyphs, new LayoutPoint(x, top), double.PositiveInfinity, LayoutAlign.Left, Inside(paragraph), OdtPieceKinds.Words,
                         maps: false, writes: true, ink: Ink(Black));
    }

    /// <summary>A line's share of its paragraph's box: the wash behind it, its sides' borders, and the top or the bottom where it is first or last.</summary>
    private void Boxed(LayoutBuilder into, OdtBoxLook box, double left, double right, double top, double height, bool first, bool last)
    {
        if (box.Background is null && !box.Bordered) return;

        var rect = new LayoutRect(left, top, Math.Max(right - left, 0), Math.Max(height, 0));

        into.Open(OdtPieceKinds.Box, stops: LayoutStops.None);
        if (box.Background is { } wash) into.Draw(new WashMark(rect, Ink(wash)));

        Bordered(into, box with
        {
            BorderTop = first ? box.BorderTop : null,
            BorderBottom = last ? box.BorderBottom : null,
        }, rect);

        into.Close();
    }
}
