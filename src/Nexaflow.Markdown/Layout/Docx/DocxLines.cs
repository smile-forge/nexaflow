using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>One line of a paragraph as laid: its own tree, how tall it is and where its baseline stands, and whether a page or a column ends after it.</summary>
/// <param name="Breaks"><c>page</c> or <c>column</c> where a break written on the line ends what it stands in after it; else null.</param>
internal sealed record DocxLine(LayoutTree Tree, double Height, double Baseline, string? Breaks);

/// <summary>
/// Sets a paragraph's words on lines, as Word does: broken where a line is full — after a space, or anywhere in East Asian text — each tab
/// reaching to its stop and setting what follows against it, a list's label hanging before the item's words, every line set to the
/// paragraph's alignment and as tall as its line spacing says. Each line is a tree of its own (<see cref="DocxLine"/>), so a page puts down
/// the lines that fall on it wherever it puts them.
/// </summary>
internal sealed class DocxLineSetter(DocxTypesetting types)
{
    private ILayoutMedium Medium => types.Medium;

    /// <summary>What lines are set of: words of one look, a tab, a break, a label, something drawn.</summary>
    private sealed class Atom
    {
        public required DocxInline Item;
        public required DocxType Type;
        public int From;
        public int To;
        public string Text = string.Empty;
        public double Width;
        public double Advance;
        public bool Space;
        public bool BreaksAfter = true;
        public bool IsTab;
        public string? Break;
        public double X;
        public bool Label;
    }

    /// <summary>The lines <paramref name="items"/> come to in a paragraph set as <paramref name="node"/> says, in <paramref name="width"/> device-independent pixels.</summary>
    public List<DocxLine> Set(ContentPart paragraph, DocxParagraph node, IReadOnlyList<DocxInline> items, double width, uint? behind)
    {
        var look = node.Look;
        var start = DocxUnits.Dip(look.Start ?? 0);
        var end = width - DocxUnits.Dip(look.End ?? 0);
        var firstLine = DocxUnits.Dip(look.FirstLineIndent);

        var atoms = Atoms(items, behind);
        var lines = new List<DocxLine>();
        var line = new List<Atom>();
        var x = start + firstLine;
        var first = true;
        string? breaks = null;

        void Finish(bool last)
        {
            lines.Add(Laid(paragraph, node, line, first ? start + firstLine : start, end, last, breaks, behind));
            line = [];
            first = false;
            breaks = null;
            x = start;
        }

        for (var at = 0; at < atoms.Count; at++)
        {
            var atom = atoms[at];

            if (atom.Break is { } kind)
            {
                atom.X = x;
                line.Add(atom);
                if (kind is "page" or "column") breaks = kind;
                Finish(last: false);
                continue;
            }

            if (atom.IsTab)
            {
                var stop = Stop(look, x, start, firstLine, atom.Label || line.All(placed => placed.Label));
                if (stop.At > end + 0.5 && line.Count > 0 && stop.Kind is "left" or "start")
                {
                    Finish(last: false);
                    stop = Stop(look, x, start, firstLine, false);
                }

                atom.X = x;
                atom.Width = atom.Advance = Math.Max(0, stop.At - x);
                atom.Text = stop.Kind + "|" + stop.Leader;
                line.Add(atom);
                x = stop.At;
                continue;
            }

            // A word that does not fit goes to the next line — or, alone on one and wider than it, is cut where the line is full.
            if (x + atom.Width > end + 0.01 && line.Any(placed => !placed.Space && placed.Break is null))
            {
                var trailing = line.Count > 0 && !line[^1].BreaksAfter;
                if (!trailing)
                {
                    Finish(last: false);
                    at--;
                    continue;
                }
            }

            if (x + atom.Width > end + 0.01 && atom.Item is DocxWordsInline && atom.To - atom.From > 1)
            {
                var fits = Fitting(atom, end - x);
                if (fits > atom.From && fits < atom.To)
                {
                    var rest = Split(atom, fits);
                    atoms.Insert(at + 1, rest);
                }
            }

            atom.X = x;
            line.Add(atom);
            x += atom.Advance;
        }

        if (line.Count > 0 || lines.Count == 0) Finish(last: true);
        return lines;
    }

    // ── Atoms ────────────────────────────────────────────────────────────────

    /// <summary>The atoms <paramref name="items"/> come to: words cut after each space and wherever the face they are set in changes.</summary>
    private List<Atom> Atoms(IReadOnlyList<DocxInline> items, uint? behind)
    {
        var atoms = new List<Atom>(items.Count * 4);

        foreach (var item in items)
        {
            switch (item)
            {
                case DocxWordsInline words:
                    Words(words, behind, atoms);
                    break;

                case DocxTabInline:
                    atoms.Add(new Atom { Item = item, Type = types.Type(item.Look, DocxScript.Ascii, behind), IsTab = true });
                    break;

                case DocxBreakInline brk:
                    atoms.Add(new Atom { Item = item, Type = types.Type(item.Look, DocxScript.Ascii, behind), Break = brk.Kind == "textWrapping" ? "line" : brk.Kind });
                    break;

                case DocxLabelInline label:
                    Label(label, behind, atoms);
                    break;

                case DocxAnchorInline:
                    atoms.Add(new Atom { Item = item, Type = types.Type(item.Look, DocxScript.Ascii, behind), BreaksAfter = false });
                    break;

                case DocxObjectInline drawn:
                    atoms.Add(new Atom { Item = item, Type = types.Type(item.Look, DocxScript.Ascii, behind), Width = drawn.Width, Advance = drawn.Width });
                    break;
            }
        }

        return atoms;
    }

    private void Words(DocxWordsInline words, uint? behind, List<Atom> atoms)
    {
        var text = words.Text;
        var at = 0;
        while (at < text.Length)
        {
            var script = DocxTypesetting.ScriptOf(text[at], words.Look.Fonts?.Hint);
            var asian = script == DocxScript.EastAsia;
            var end = at;

            if (asian) end = at + (char.IsHighSurrogate(text[at]) && at + 1 < text.Length ? 2 : 1);
            else
            {
                while (end < text.Length && !char.IsWhiteSpace(text[end]) && Same(text[end], script, words) && !Breaking(text, end, at)) end++;
                if (end == at) end++;
            }

            // The spaces after a word go with it: they hang past the end of a full line.
            var spaces = end;
            while (spaces < text.Length && text[spaces] == ' ') spaces++;

            atoms.Add(Measured(new Atom { Item = words, Type = types.Type(words.Look, script, behind), From = at, To = spaces, Space = end == at }));
            at = spaces;
        }
    }

    private static bool Same(char c, DocxScript script, DocxWordsInline words)
    {
        var now = DocxTypesetting.ScriptOf(c, words.Look.Fonts?.Hint);
        return now == script || (now is DocxScript.Ascii or DocxScript.HighAnsi && script is DocxScript.Ascii or DocxScript.HighAnsi
                                 && words.Look.Fonts?.Ascii == words.Look.Fonts?.HighAnsi);
    }

    /// <summary>Whether a line may break before <paramref name="at"/>: after a hyphen or a dash written in a word.</summary>
    private static bool Breaking(string text, int at, int wordStart) => at > wordStart && text[at - 1] is '-' or '\u2010' or '\u2013' or '\u2014' or '/';

    private Atom Measured(Atom atom)
    {
        var words = (DocxWordsInline)atom.Item;
        atom.Text = Drawn(words.Text.AsSpan(atom.From, atom.To - atom.From), atom.Type);
        var (width, advance) = Medium.Measuring(atom.Type.Face, atom.Type.Size).Of(atom.Text);

        var spacing = DocxUnits.Dip(atom.Type.Look.Spacing ?? 0) * atom.Text.Length;
        var stretch = atom.Type.Look.Stretch ?? 1;
        atom.Width = (width * stretch) + spacing;
        atom.Advance = (advance * stretch) + spacing;
        return atom;
    }

    /// <summary>Characters as they are drawn in <paramref name="type"/>: as capitals where it says so, one for one.</summary>
    private static string Drawn(ReadOnlySpan<char> written, DocxType type)
    {
        if (!type.Capitals && !type.SmallCapitals) return written.ToString();

        var drawn = new char[written.Length];
        for (var at = 0; at < written.Length; at++) drawn[at] = char.ToUpperInvariant(written[at]);
        return new string(drawn);
    }

    /// <summary>Where a word too wide for its line is cut: after the last character that still fits in <paramref name="room"/>.</summary>
    private int Fitting(Atom atom, double room)
    {
        var words = (DocxWordsInline)atom.Item;
        var measure = Medium.Measuring(atom.Type.Face, atom.Type.Size);
        var fits = atom.From;
        for (var at = atom.From + 1; at <= atom.To; at++)
        {
            if (measure.Of(Drawn(words.Text.AsSpan(atom.From, at - atom.From), atom.Type)).Width > room) break;
            fits = at;
        }

        return Math.Max(fits, atom.From + 1);
    }

    private Atom Split(Atom atom, int at)
    {
        var rest = new Atom { Item = atom.Item, Type = atom.Type, From = at, To = atom.To };
        atom.To = at;
        Measured(atom);
        return Measured(rest);
    }

    private void Label(DocxLabelInline label, uint? behind, List<Atom> atoms)
    {
        var type = types.Type(label.Look, DocxScript.Ascii, behind);
        var (width, advance) = Medium.Measuring(type.Face, type.Size).Of(label.Label.Text);
        atoms.Add(new Atom { Item = label, Type = type, Text = label.Label.Text, Width = width, Advance = advance, Label = true, BreaksAfter = false });

        switch (label.Label.Suffix)
        {
            case "tab":
                atoms.Add(new Atom { Item = label, Type = type, IsTab = true, Label = true, BreaksAfter = false });
                break;
            case "space":
                var (spaceWidth, spaceAdvance) = Medium.Measuring(type.Face, type.Size).Of(" ");
                atoms.Add(new Atom { Item = label, Type = type, Text = " ", Width = spaceWidth, Advance = spaceAdvance, Space = true, Label = true, BreaksAfter = false });
                break;
        }
    }

    // ── Tabs ────────────────────────────────────────────────────────────────

    /// <summary>
    /// The stop a tab at <paramref name="x"/> reaches: the paragraph's next stop past it — its hanging indent among them, for a tab after a
    /// list's label or a hanging first line — else the next of the document's default stops.
    /// </summary>
    private (double At, string Kind, string Leader) Stop(DocxParagraphLook look, double x, double start, double firstLine, bool hangs)
    {
        const double Past = 0.01;

        (double At, string Kind, string Leader)? found = null;
        foreach (var stop in look.Tabs ?? [])
        {
            if (stop.Kind is "clear" or "bar") continue;

            var at = DocxUnits.Dip(stop.At);
            if (at <= x + Past) continue;
            found = (at, stop.Kind, stop.Leader);
            break;
        }

        // A hanging indent is a stop of its own, for whatever stands in the hanging part of the first line.
        if (firstLine < 0 && start > x + Past && (hangs || x < start) && (found is null || start < found.Value.At)) return (start, "left", "none");

        if (found is { } explicitStop) return explicitStop;

        var every = DocxUnits.Dip(types.Facts.Settings.DefaultTab);
        var next = (Math.Floor((x + Past) / every) + 1) * every;
        return (next, "left", "none");
    }

    // ── Laying a line ───────────────────────────────────────────────────────

    private DocxLine Laid(ContentPart paragraph, DocxParagraph node, List<Atom> atoms, double lineStart, double end, bool last, string? breaks, uint? behind)
    {
        var look = node.Look;

        // What stands against a right, centre or decimal tab is set against it once the line holds it all.
        Tabbed(atoms);

        var drawn = atoms.Where(atom => atom.Break is null).ToList();

        // The metrics of every look on the line, and of the paragraph's mark for a line holding nothing.
        var ascent = 0.0;
        var descent = 0.0;
        foreach (var atom in drawn.Count > 0 ? drawn : [new Atom { Item = new DocxTabInline(paragraph, node.Mark), Type = types.Type(node.Mark, DocxScript.Ascii, behind) }])
        {
            var (above, below) = Metrics(atom.Type);
            if (atom.Item is DocxObjectInline drawnObject)
            {
                ascent = Math.Max(ascent, drawnObject.Height);
                descent = Math.Max(descent, drawnObject.Depth);
                continue;
            }

            ascent = Math.Max(ascent, above + Math.Max(0, atom.Type.Lift));
            descent = Math.Max(descent, below - Math.Min(0, atom.Type.Lift));
        }

        if (atoms.Count > 0 && atoms[^1].Break is not null && drawn.Count == 0)
        {
            var (above, below) = Metrics(atoms[^1].Type);
            ascent = Math.Max(ascent, above);
            descent = Math.Max(descent, below);
        }

        var natural = ascent + descent;
        var (height, baseline) = Spaced(look, natural, ascent);

        // Alignment: the room left on the line, shared out as the paragraph says.
        var used = drawn.Count == 0 ? lineStart : TrimmedEnd(drawn);
        var room = Math.Max(0, end - used);
        // A line holding only something that stands on its line as it says itself — a display formula — is set as it says.
        var justification = drawn is [{ Item: DocxObjectInline { Justification: { } own } }] ? own : look.Justification ?? "left";
        var shift = justification switch
        {
            "center" => room / 2,
            "right" or "end" => room,
            _ => 0,
        };

        var widen = justification is "both" or "distribute" && (!last || justification == "distribute") && breaks is null ? room : 0;
        Justified(drawn, widen, shift);

        var build = new LayoutBuilder(Medium);
        build.Open(breaks is null ? DocxPieceKinds.Line : DocxPieceKinds.Line + ":" + breaks, stops: LayoutStops.None);
        build.Reserves(0, height);

        foreach (var segment in Segments(drawn))
            Segment(build, segment, baseline);

        // A break draws nothing, and is somewhere to stand either side of.
        foreach (var atom in atoms)
        {
            if (atom.Break is null || atom.Item.Part is null) continue;

            build.Open(DocxPieceKinds.Break, atom.Item.Part, new LayoutPoint(atom.X + shift, 0), LayoutStops.Both);
            build.Covers(new LayoutRect(0, 0, 0.5, height));
            build.Close();
        }

        // A line holding nothing is still somewhere to stand: at the paragraph's end, where its words would be written.
        if (atoms.Count == 0) Empty(build, paragraph, node, lineStart + shift, height, behind);

        build.Covers(new LayoutRect(0, 0, Math.Max(end, 1), height));
        build.Close();

        return new DocxLine(build.Seal(), height, baseline, breaks);
    }

    /// <summary>The ascent and descent of <paramref name="type"/>'s face at its size, read off one space set in it.</summary>
    private readonly Dictionary<DocxType, (double, double)> _metrics = [];

    private (double Above, double Below) Metrics(DocxType type)
    {
        if (_metrics.TryGetValue(type, out var known)) return known;

        var space = Medium.Shape(" ", type.Face, type.Size, type.Ink);
        return _metrics[type] = (space.Baseline, space.Height - space.Baseline);
    }

    /// <summary>How tall a line of <paramref name="natural"/> height comes to by the paragraph's line spacing, and where its baseline stands.</summary>
    private static (double Height, double Baseline) Spaced(DocxParagraphLook look, double natural, double ascent)
    {
        var line = look.Line ?? 1;
        switch (look.LineRule ?? "auto")
        {
            case "exact":
                var exact = DocxUnits.Dip(line);
                return (exact, Math.Max(0, ascent + ((exact - natural) * 0.8)));

            case "atLeast":
                var least = Math.Max(DocxUnits.Dip(line), natural);
                return (least, ascent + (least - natural));

            default:
                var multiple = natural * Math.Max(line, 0.06);
                return (multiple, ascent + Math.Max(0, (multiple - natural) * 0.8));
        }
    }

    private static double TrimmedEnd(List<Atom> drawn)
    {
        var last = drawn[^1];
        if (last.Space || last.IsTab) return last.X + (last.IsTab ? last.Advance : 0);

        return last.X + last.Width;
    }

    /// <summary>Spreads <paramref name="widen"/> over the line's spaces, and moves every atom by <paramref name="shift"/>.</summary>
    private static void Justified(List<Atom> drawn, double widen, double shift)
    {
        // Only what follows the last tab is spread: what stands before it stands at its stops.
        var from = drawn.FindLastIndex(atom => atom.IsTab) + 1;
        var gaps = 0;
        for (var at = from; at < drawn.Count - 1; at++)
            if (drawn[at].To > drawn[at].From && drawn[at].Item is DocxWordsInline words && words.Text[drawn[at].To - 1] == ' ') gaps++;

        var each = gaps > 0 ? widen / gaps : 0;
        var moved = 0.0;
        for (var at = 0; at < drawn.Count; at++)
        {
            drawn[at].X += shift + (at >= from ? moved : 0);
            if (at >= from && at < drawn.Count - 1 && drawn[at].Item is DocxWordsInline w && drawn[at].To > drawn[at].From && w.Text[drawn[at].To - 1] == ' ')
                moved += each;
        }
    }

    /// <summary>Sets what follows each right, centre and decimal tab against its stop, up to the next tab or the line's end.</summary>
    private static void Tabbed(List<Atom> atoms)
    {
        for (var at = 0; at < atoms.Count; at++)
        {
            var tab = atoms[at];
            if (!tab.IsTab) continue;

            var kind = tab.Text.Split('|')[0];
            if (kind is "left" or "start" or "num" or "bar") continue;

            var next = atoms.FindIndex(at + 1, atom => atom.IsTab || atom.Break is not null);
            var upTo = next < 0 ? atoms.Count : next;
            if (upTo == at + 1) continue;

            var stop = tab.X + tab.Width;
            var width = 0.0;
            var point = -1.0;
            for (var after = at + 1; after < upTo; after++)
            {
                if (kind == "decimal" && point < 0 && atoms[after].Text.IndexOfAny(['.', ',']) is var dot and >= 0)
                    point = width + (atoms[after].Advance * dot / Math.Max(1, atoms[after].Text.Length));
                width += after == upTo - 1 ? atoms[after].Width : atoms[after].Advance;
            }

            var before = kind switch
            {
                "right" or "end" => width,
                "center" => width / 2,
                "decimal" => point >= 0 ? point : width,
                _ => 0,
            };

            var newWidth = Math.Max(0, tab.Width - before);
            var by = newWidth - tab.Width;
            tab.Width = tab.Advance = newWidth;
            for (var after = at + 1; after < atoms.Count; after++) atoms[after].X += by;
        }
    }

    // ── Segments ────────────────────────────────────────────────────────────

    /// <summary>Atoms set together: words of one item and one look written one after another, or one atom that is no words.</summary>
    private sealed record Stretch(List<Atom> Atoms);

    private static IEnumerable<Stretch> Segments(List<Atom> drawn)
    {
        List<Atom>? open = null;
        foreach (var atom in drawn)
        {
            var joins = open is not null && atom.Item is DocxWordsInline && ReferenceEquals(open[^1].Item, atom.Item)
                        && open[^1].Type == atom.Type && open[^1].To == atom.From && Math.Abs(open[^1].X + open[^1].Advance - atom.X) < 0.01;
            if (joins)
            {
                open!.Add(atom);
                continue;
            }

            if (open is not null) yield return new Stretch(open);
            open = [atom];
        }

        if (open is not null) yield return new Stretch(open);
    }

    private void Segment(LayoutBuilder build, Stretch segment, double baseline)
    {
        var first = segment.Atoms[0];
        switch (first.Item)
        {
            case DocxWordsInline words:
                Words(build, words, segment.Atoms, baseline);
                break;

            case DocxLabelInline when !first.IsTab:
                Label(build, first, baseline);
                break;

            case DocxTabInline or DocxLabelInline when first.IsTab:
                Tab(build, first, baseline);
                break;

            case DocxObjectInline drawn:
                drawn.Lay(build, new LayoutPoint(first.X, baseline - drawn.Height - first.Type.Lift));
                break;

            // Where a floating drawing is anchored: nothing drawn, and nowhere to stand — the page the line lands on places the drawing.
            case DocxAnchorInline anchored:
                build.Open(DocxPieceKinds.Anchor, anchored.Part, new LayoutPoint(first.X, 0), LayoutStops.None);
                build.Close();
                break;
        }
    }

    private void Words(LayoutBuilder build, DocxWordsInline words, List<Atom> atoms, double baseline)
    {
        var from = atoms[0].From;
        var to = atoms[^1].To;
        var type = atoms[0].Type;
        var text = Drawn(words.Text.AsSpan(from, to - from), type);

        var glyphs = Medium.Shape(text, type.Face, type.Size, type.Ink);
        var at = new LayoutPoint(atoms[0].X, baseline - glyphs.Baseline - type.Lift);

        var letters = new LayoutLetters(words.From[from..to], words.To[from..to]);

        build.Open(DocxPieceKinds.Words, words.Part, at, LayoutStops.Both);
        if (type.Wash is { } wash) build.Draw(new WashMark(new LayoutRect(0, 0, glyphs.WidthWithSpace, glyphs.Height), types.Ink(wash)));

        build.Draw(new TextMark(glyphs, default, type.Ink));
        build.Words(new LayoutWords(glyphs, default, Maps: true, Writes: false, letters));

        var tracked = words.Tracked;
        var ruled = tracked is { Inserted: true } ? "single" : type.Underline;
        var ink = tracked is not null ? types.Ink(Author(tracked.Author)) : type.Ink;
        if (ruled is not null) Underlined(build, glyphs, ruled, type, ink, words.Link is not null);
        if (type.Strike || tracked is { Inserted: false }) Struck(build, glyphs, type, ink, twice: false);
        if (type.DoubleStrike) Struck(build, glyphs, type, ink, twice: true);

        if (words.Link is { } link) build.Links(link);
        build.Close();
    }

    private void Label(LayoutBuilder build, Atom atom, double baseline)
    {
        var glyphs = Medium.Shape(atom.Text.Length == 0 ? " " : atom.Text, atom.Type.Face, atom.Type.Size, atom.Type.Ink);
        var label = ((DocxLabelInline)atom.Item).Label;

        // A label stands against where the item's first line starts as its level justifies it.
        var x = label.Justification switch
        {
            "center" => atom.X - (atom.Width / 2),
            "right" or "end" => atom.X - atom.Width,
            _ => atom.X,
        };

        build.Open(DocxPieceKinds.Label, null, new LayoutPoint(x, baseline - glyphs.Baseline - atom.Type.Lift), LayoutStops.None);
        build.Draw(new TextMark(glyphs, default, atom.Type.Ink));
        build.Close();
    }

    private void Tab(LayoutBuilder build, Atom atom, double baseline)
    {
        var leader = atom.Text.Split('|') is [_, var written] ? written : "none";
        var (above, below) = Metrics(atom.Type);

        build.Open(DocxPieceKinds.Tab, atom.Item.Part, new LayoutPoint(atom.X, baseline - above), atom.Item.Part is null ? LayoutStops.None : LayoutStops.Both);
        build.Covers(new LayoutRect(0, 0, Math.Max(atom.Width, 0.5), above + below));

        if (leader is not "none" && atom.Width > 0)
        {
            var mark = leader switch
            {
                "dot" => '.',
                "middleDot" => '\u00B7',
                "hyphen" => '-',
                "underscore" or "heavy" => '_',
                _ => ' ',
            };

            var one = Medium.Measuring(atom.Type.Face, atom.Type.Size).Of(mark.ToString()).Advance;
            if (one > 0)
            {
                var count = (int)Math.Floor(atom.Width / one);
                if (count > 0)
                {
                    var dots = Medium.Shape(new string(mark, count), atom.Type.Face, atom.Type.Size, atom.Type.Ink);
                    build.Draw(new TextMark(dots, new LayoutPoint(atom.Width - dots.WidthWithSpace, 0), atom.Type.Ink));
                }
            }
        }

        build.Close();
    }

    /// <summary>Somewhere to stand on a line holding nothing: at the end of the paragraph, where its first words would be written.</summary>
    private void Empty(LayoutBuilder build, ContentPart paragraph, DocxParagraph node, double x, double height, uint? behind)
    {
        var closing = paragraph.Children.LastOrDefault(part => !part.Derived) ?? paragraph;
        var type = types.Type(node.Mark, DocxScript.Ascii, behind);
        var glyphs = Medium.Shape(string.Empty, type.Face, type.Size, type.Ink);

        build.Open(DocxPieceKinds.Mark, new PartSlice(closing, 0, 0), new LayoutPoint(x, 0), LayoutStops.Before);
        build.Words(new LayoutWords(glyphs, default, Maps: true, Writes: false, new LayoutLetters([], [])));
        build.Covers(new LayoutRect(0, 0, 1, height));
        build.Close();
    }

    // ── Rules ───────────────────────────────────────────────────────────────

    private void Underlined(LayoutBuilder build, IShapedText glyphs, string style, DocxType type, LayoutInk ink, bool link)
    {
        var colour = type.Look.UnderlineColor is { } color && types.Facts.Theme.Resolved(color) is { } rgb ? types.Ink(rgb) : ink;
        var width = glyphs.Width;
        var y = glyphs.Baseline + (type.Size * 0.11);
        var thin = Math.Max(type.Size / 16, 0.75);
        var heavy = style.Contains("Heavy", StringComparison.Ordinal) || style == "thick" ? thin * 2 : thin;

        switch (style)
        {
            case "double":
                Rule(build, 0, width, y - (thin * 0.8), thin, colour, default);
                Rule(build, 0, width, y + (thin * 1.2), thin, colour, default);
                break;

            case "wave" or "wavyHeavy" or "wavyDouble":
                Wave(build, width, y, heavy, colour);
                if (style == "wavyDouble") Wave(build, width, y + (thin * 2.5), thin, colour);
                break;

            default:
                ReadOnlySpan<double> dashes = style switch
                {
                    "dotted" or "dottedHeavy" => [1, 2],
                    "dash" or "dashedHeavy" => [4, 3],
                    "dashLong" or "dashLongHeavy" => [8, 3],
                    "dotDash" or "dashDotHeavy" => [4, 2, 1, 2],
                    "dotDotDash" or "dashDotDotHeavy" => [4, 2, 1, 2, 1, 2],
                    _ => default,
                };
                Rule(build, 0, width, y, heavy, colour, dashes);
                break;
        }
    }

    private void Rule(LayoutBuilder build, double from, double to, double y, double thickness, LayoutInk ink, ReadOnlySpan<double> dashes)
    {
        if (dashes.IsEmpty)
        {
            build.Draw(new RuleMark(new LayoutRect(from, y - (thickness / 2), Math.Max(0, to - from), thickness), ink));
            return;
        }

        var line = Medium.Line(new LayoutPoint(from, y), new LayoutPoint(to, y));
        build.Draw(new GeometryMark(line, null, Medium.Stroke(ink, thickness, dashes)));
    }

    private void Wave(LayoutBuilder build, double width, double y, double thickness, LayoutInk ink)
    {
        var step = Math.Max(thickness * 3, 2);
        var outline = Medium.Outline(evenOdd: false);
        outline.Begin(new LayoutPoint(0, y), filled: false, closed: false);
        var up = true;
        for (var x = 0.0; x < width; x += step)
        {
            outline.QuadraticTo(new LayoutPoint(x + (step / 2), y + (up ? -step / 2 : step / 2)), new LayoutPoint(Math.Min(width, x + step), y));
            up = !up;
        }

        build.Draw(new GeometryMark(outline.Close(), null, Medium.Stroke(ink, thickness)));
    }

    private void Struck(LayoutBuilder build, IShapedText glyphs, DocxType type, LayoutInk ink, bool twice)
    {
        var y = glyphs.Baseline - (type.Size * 0.28);
        var thin = Math.Max(type.Size / 18, 0.75);
        if (twice)
        {
            Rule(build, 0, glyphs.Width, y - thin, thin, ink, default);
            Rule(build, 0, glyphs.Width, y + thin, thin, ink, default);
        }
        else Rule(build, 0, glyphs.Width, y, thin, ink, default);
    }

    /// <summary>The colour a reviewer's changes are marked in, the same reviewer the same colour — Word's own reviewers' colours.</summary>
    public static uint Author(string? author)
    {
        ReadOnlySpan<uint> colours = [0xFFC00000, 0xFF2E74B5, 0xFF548235, 0xFF7030A0, 0xFFC55A11, 0xFF0070C0, 0xFFBF8F00, 0xFF833C0B];
        var hash = 0;
        foreach (var c in author ?? string.Empty) hash = (hash * 31) + c;

        return colours[(int)((uint)hash % (uint)colours.Length)];
    }
}

/// <summary>What the pieces of a laid document are.</summary>
public static class DocxPieceKinds
{
    public const string Pages = "docx-pages";
    public const string Page = "docx-page";
    public const string Paragraph = "docx-paragraph";
    public const string Line = "docx-line";
    public const string Words = "docx-words";
    public const string Label = "docx-label";
    public const string Tab = "docx-tab";
    public const string Break = "docx-break";
    public const string Anchor = "docx-anchor";
    public const string Mark = "docx-mark";
    public const string Table = "docx-table";
    public const string Row = "docx-row";
    public const string Cell = "docx-cell";
    public const string Decoration = "docx-decoration";
    public const string Drawing = "docx-drawing";
    public const string Header = "docx-header";
    public const string Footer = "docx-footer";
    public const string Notes = "docx-notes";
}
