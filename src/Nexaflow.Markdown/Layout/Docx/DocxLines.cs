using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Hyphenation;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Sets a paragraph's words on lines, as Word does: broken where a line is full — after a space, or anywhere in East Asian text — each tab
/// reaching to its stop and setting what follows against it, a list's label hanging before the item's words, every line set to the
/// paragraph's alignment and as tall as its line spacing says. Each line is a tree of its own (<see cref="DocxLine"/>), so a page puts down
/// the lines that fall on it wherever it puts them.
/// </summary>
internal sealed class DocxLineSetter(DocxTypesetting types)
{
    private ILayoutMedium Medium => types.Medium;

    /// <summary>
    /// How much of its width each space between words may give up so that one more word fits a justified line: a quarter, as Word 2013 and
    /// later lay a document out (compatibility mode 15). Word 2010 and earlier give up none.
    /// </summary>
    private const double SpaceSqueeze = 0.25;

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
        public BidiKind Kind = BidiKind.Neutral;

        /// <summary>How wide the hyphen drawn after it is, where a line ends inside a word after it — nought where none is.</summary>
        public double Hyphen;

        /// <summary>Which of the paragraph's pieces it is — the same for the rest of a word cut where its line was full.</summary>
        public int Origin;
    }

    /// <summary>
    /// The lines <paramref name="items"/> come to in a paragraph set as <paramref name="node"/> says, in <paramref name="width"/> device-independent
    /// pixels — from <paramref name="resume"/>, where a line set before was left off, as lines after the paragraph's first. Where <paramref name="room"/>
    /// says what stands beside the paragraph keeps text off, each line is set in the room it leaves the line, as Word sets text round something
    /// floating: in each stretch left either side of it, in turn, a line with no stretch wide enough for its next word moved down to where the room
    /// changes. A line found taller than the room was asked for is set again in the room a line that tall has.
    /// </summary>
    public List<DocxLine> Set(ContentPart paragraph, DocxParagraph node, IReadOnlyList<DocxInline> items, double width, uint? behind,
                              IDocxLineRoom? room = null, DocxResume resume = default)
    {
        var look = node.Look;
        var lines = new List<DocxLine>();
        var setting = new LineSetting
        {
            Paragraph = paragraph, Node = node, Width = width, Behind = behind, Room = room, Atoms = this.Resumed(Atoms(items, behind), resume),
            Start = DocxUnits.Dip(look.Start ?? 0), End = width - DocxUnits.Dip(look.End ?? 0), FirstLine = DocxUnits.Dip(look.FirstLineIndent),
            RightToLeft = look.RightToLeft == true, First = resume == default, From = resume,
            Hyphenates = types.Facts.Settings.AutoHyphenation && look.SuppressAutoHyphens != true, Hyphens = resume.Hyphens,
            Squeezes = types.Facts.Settings.CompatibilityMode >= 15 && look.Justification is "both" or "distribute",
        };

        var guess = room is null ? 0 : this.MarkHeight(node, behind);
        var top = 0.0;
        var at = 0;

        // A break ending the paragraph's words leaves its mark on a line of its own.
        var owed = setting.Atoms is [.., { Break: "line" }];
        while (at < setting.Atoms.Count || lines.Count == 0 || owed)
        {
            owed &= at < setting.Atoms.Count;
            var (line, next) = this.Row(setting, at, top, guess);

            // A line taller than the room was asked for is set again in the room a line as tall has, once, where that room is otherwise.
            if (room is not null && line.Height - setting.Gap > guess + 0.5 && this.Otherwise(setting, top, line.Height - setting.Gap))
                (line, next) = this.Row(setting, at, top, line.Height - setting.Gap);

            lines.Add(line);
            setting.Hyphens = setting.Hyphenated ? setting.Hyphens + 1 : 0;
            guess = line.Height - setting.Gap;
            top += line.Height;
            setting.First = false;
            at = next;
        }

        return lines;
    }

    /// <summary>What setting one paragraph's lines works from, and the line being set.</summary>
    private sealed class LineSetting
    {
        public required ContentPart Paragraph;
        public required DocxParagraph Node;
        public required double Width;
        public required uint? Behind;
        public required IDocxLineRoom? Room;
        public required List<Atom> Atoms;
        public required double Start;
        public required double End;
        public required double FirstLine;
        public required bool RightToLeft;
        public required bool First;

        /// <summary>Where in the paragraph its lines are set from.</summary>
        public required DocxResume From;

        /// <summary>Whether the spaces between its words give up some of their width so that one more word fits (<see cref="SpaceSqueeze"/>).</summary>
        public required bool Squeezes;

        /// <summary>The line's stretches of room, from the paragraph's start side, and where among the line's atoms each stretch's own start.</summary>
        public readonly List<(double Start, double End)> Rooms = [];
        public readonly List<int> Opens = [];

        /// <summary>How far the line was moved down past what left it no room, and where down the paragraph its room next changes.</summary>
        public double Gap;
        public double Below;

        /// <summary>The room a band of the page leaves, from the paragraph's left, as the room asked says it.</summary>
        public readonly List<(double Start, double End)> Free = [];

        /// <summary>
        /// Whether its words are hyphenated where its patterns say, as the document asks and the paragraph lets it; how many lines in a row before
        /// the line being set ended in a hyphen; and whether that line does.
        /// </summary>
        public required bool Hyphenates;
        public int Hyphens;
        public bool Hyphenated;
    }

    /// <summary>
    /// One line of <paramref name="setting"/>'s paragraph from atom <paramref name="at"/>, <paramref name="top"/> down it — and <paramref name="gap"/>
    /// further, moved down past what left it no room — taken as <paramref name="height"/> tall to find its room, and the atom the next line starts at.
    /// </summary>
    private (DocxLine Line, int Next) Row(LineSetting setting, int at, double top, double height, double gap = 0)
    {
        var atoms = setting.Atoms;
        var line = new List<Atom>();
        var rowStart = at;
        setting.Gap = gap;
        setting.Hyphenated = false;
        while (!this.Roomed(setting, top + setting.Gap, height, setting.Rooms)) setting.Gap = setting.Below - top;

        setting.Opens.Clear();
        setting.Opens.Add(0);
        var spot = 0;
        var x = setting.Rooms[0].Start;

        // What the spaces between the words in the stretch of room being filled may give up, since its last tab: room a word may also take.
        var given = 0.0;
        string? breaks = null;
        var resume = setting.First || atoms.Count == 0 ? setting.From
                   : at < atoms.Count ? new DocxResume(atoms[at].Origin, atoms[at].From, setting.Hyphens)
                   : new DocxResume(atoms[^1].Origin + 1, 0, setting.Hyphens);

        // The line's last tab, while what follows it is still to be set against its stop: none, or a right, centre or decimal one.
        Atom? aligning = null;

        // Sets it, once the line's next tab, its next stretch of room or its end is come to.
        void Aligned()
        {
            if (aligning is not null && line.IndexOf(aligning) is var tab and >= 0) x += Tabbed(line, tab, setting.Rooms[spot].End);
            aligning = null;
        }

        // Where what reaches <c>edge</c>, set from the last tab's stop on, may be drawn back to against that stop: into the room the tab leaves before it.
        double Reaching(double edge) => aligning is null || aligning.Text.StartsWith("decimal", StringComparison.Ordinal)
            ? edge
            : Math.Max(edge - aligning.Width, aligning.X + aligning.Width);

        DocxLine Laid(bool last)
        {
            Aligned();
            return this.Laid(setting, line, last, breaks, resume);
        }

        // Words go on in the line's next stretch of room, where it has one.
        bool NextRoom()
        {
            if (spot + 1 >= setting.Rooms.Count) return false;

            Aligned();
            spot++;
            setting.Opens.Add(line.Count);
            x = setting.Rooms[spot].Start;
            given = 0;
            return true;
        }

        bool HoldsWords(int from)
        {
            for (var each = from; each < line.Count; each++)
                if (!line[each].Space && line[each].Break is null) return true;

            return false;
        }

        for (; at < atoms.Count; at++)
        {
            var atom = atoms[at];
            var end = setting.Rooms[spot].End;

            if (atom.Break is { } kind)
            {
                atom.X = x;
                line.Add(atom);
                if (kind is "page" or "column") breaks = kind;
                return (Laid(last: false), at + 1);
            }

            if (atom.IsTab)
            {
                // A tab reaching past its stretch of room goes on in the line's next stretch, to the first stop there; with none left, on the next line.
                Aligned();
                var stop = atom.Item is DocxPositionTabInline placing
                    ? Positioned(placing, setting)
                    : Stop(setting.Node.Look, x, setting.Start, setting.FirstLine, atom.Label || line.All(placed => placed.Label));
                if (stop.At > end + 0.5 && stop.Kind is "left" or "start")
                {
                    if (NextRoom())
                    {
                        at--;
                        continue;
                    }

                    if (line.Count > 0) return (Laid(last: false), at);
                }

                atom.X = x;
                atom.Width = atom.Advance = Math.Max(0, stop.At - x);
                atom.Text = stop.Kind + "|" + stop.Leader;
                line.Add(atom);
                x += atom.Width;
                given = 0;
                if (stop.Kind is "right" or "end" or "center" or "decimal") aligning = atom;
                continue;
            }

            // What is set against a stop past the line's end ends at the stop.
            if (aligning is not null) end = Math.Max(end, aligning.X + aligning.Width);
            if (Reaching(x + atom.Width) > end + given + 0.01)
            {
                // A word that does not fit in the line's last stretch of room is hyphenated where it may be, as far along as fits with its hyphen.
                if (spot + 1 >= setting.Rooms.Count && atom is { Item: DocxWordsInline, Space: false } && this.Hyphenating(setting, line, atoms, at, x, end) is { } after)
                    return (Laid(last: false), after);
                // A word that does not fit goes on in the line's next stretch of room, or on the next line — with what it is glued to, from the
                // stretch's last chance to break; glued to all the line holds, it is cut where the line is full.
                var opens = setting.Opens[spot];
                var glued = line.Count > opens && !line[^1].BreaksAfter;
                if (glued && HoldsWords(opens))
                {
                    var chance = line.FindLastIndex(line.Count - 1, line.Count - opens, placed => placed.BreaksAfter);
                    var from = chance >= opens ? chance + 1 : opens;
                    var kept = line.Take(from).Any(placed => !placed.Space && placed.Break is null);
                    if (from > 0 && (kept || spot + 1 < setting.Rooms.Count))
                    {
                        var carried = atoms.IndexOf(line[from], rowStart);
                        line.RemoveRange(from, line.Count - from);
                        if (NextRoom())
                        {
                            at = carried - 1;
                            continue;
                        }

                        return (Laid(last: false), carried);
                    }
                }
                if (!glued || !HoldsWords(setting.Opens[spot]))
                {
                    if (NextRoom())
                    {
                        at--;
                        continue;
                    }

                    if (HoldsWords(0)) return (Laid(last: false), at);

                    // Alone on a line something floating narrows, it moves the line down past it; alone on a line nothing narrows, it is cut below.
                    if (!double.IsPositiveInfinity(setting.Below)) return this.Row(setting, rowStart, top, height, setting.Below - top);
                }

                // A word wider than its line is cut where the line is full: before this run of it, where none of the run fits beside what the line
                // holds, and otherwise after the last of its letters that fits — at least one, on a line of its own.
                if (atom.Item is DocxWordsInline)
                {
                    var fits = Fitting(atom, end - Reaching(x));
                    if (fits == atom.From && HoldsWords(setting.Opens[spot]))
                    {
                        if (NextRoom())
                        {
                            at--;
                            continue;
                        }

                        return (Laid(last: false), at);
                    }

                    fits = Math.Max(fits, atom.From + 1);
                    if (fits < atom.To) atoms.Insert(at + 1, Split(atom, fits));
                }
            }

            atom.X = x;
            line.Add(atom);
            x += atom.Advance;
            if (setting.Squeezes && atom.Item is DocxWordsInline words && atom.To > atom.From && words.Text[atom.To - 1] == ' ')
                given += SpaceSqueeze * (atom.Advance - atom.Width);
        }

        return (Laid(last: true), at);
    }

    /// <summary>
    /// Where the word that does not fit at <paramref name="at"/> breaks with a hyphen, as Word breaks it: at a soft hyphen written in it, or — where the
    /// document hyphenates and the paragraph lets it — where its language's patterns may break it, so long as leaving it whole would leave more than
    /// the hyphenation zone empty at the line's end. Not on a line one too many in a row ending in a hyphen. The furthest place that fits with its
    /// hyphen ends the line, which is cut there; what is returned is where the next line starts — null where the word does not break here.
    /// </summary>
    private int? Hyphenating(LineSetting setting, List<Atom> line, List<Atom> atoms, int at, double x, double end)
    {
        var settings = types.Facts.Settings;
        if (settings.ConsecutiveHyphenLimit > 0 && setting.Hyphens >= settings.ConsecutiveHyphenLimit) return null;

        // The word: what the line holds of it since its last chance to break, the piece that does not fit, and what is glued on after that.
        var opens = setting.Opens[^1];
        var begins = line.Count;
        while (begins > opens && line[begins - 1] is { Item: DocxWordsInline, BreaksAfter: false, Space: false }) begins--;
        var ends = at;
        while (ends + 1 < atoms.Count && !atoms[ends].BreaksAfter && atoms[ends + 1] is { Item: DocxWordsInline, Space: false }) ends++;

        var parts = new List<Atom>(line.Count - begins + ends - at + 1);
        parts.AddRange(line.GetRange(begins, line.Count - begins));
        parts.AddRange(atoms.GetRange(at, ends - at + 1));

        var written = new StringBuilder();
        var starts = new int[parts.Count];
        for (var each = 0; each < parts.Count; each++)
        {
            starts[each] = written.Length;
            written.Append(((DocxWordsInline)parts[each].Item).Text, parts[each].From, parts[each].To - parts[each].From);
        }

        var word = written.ToString();

        // A soft hyphen written in the word is where it breaks, and nowhere else.
        var places = new List<int>();
        for (var letter = 1; letter < word.Length; letter++)
            if (word[letter - 1] == '\u00AD') places.Add(letter);

        if (places.Count == 0)
        {
            if (!setting.Hyphenates) return null;

            var kept = begins > opens ? line[begins - 1] : null;
            var empty = end - (kept is null ? setting.Rooms[^1].Start : kept.X + kept.Width);
            if (empty < DocxUnits.Dip(settings.HyphenationZone)) return null;

            var first = 0;
            while (first < word.Length && !char.IsLetter(word[first])) first++;
            var last = word.Length;
            while (last > first && !char.IsLetter(word[last - 1])) last--;
            if (last - first < 2) return null;

            var letters = word.AsSpan(first, last - first);
            if (settings.DoNotHyphenateCaps && AllCapitals(letters)) return null;

            var speaking = parts[Array.FindLastIndex(starts, start => start <= first)].Type.Look.Language ?? settings.ThemeLanguage;
            if (speaking is null) return null;

            var dash = speaking.IndexOf('-');
            if (Hyphenator.For(dash < 0 ? speaking : speaking[..dash], dash < 0 ? null : speaking[(dash + 1)..]) is not { } hyphenator) return null;
            foreach (var place in hyphenator.Points(letters)) places.Add(first + place);
        }

        // The furthest place that fits with its hyphen: in what the line holds of the word, or in the piece that does not fit — any further
        // along would need that piece whole.
        var placed = line.Count - begins;
        for (var choice = places.Count - 1; choice >= 0; choice--)
        {
            var place = places[choice];
            var part = Array.FindLastIndex(starts, start => start < place);
            if (part > placed) continue;

            var piece = parts[part];
            var cut = piece.From + (place - starts[part]);
            var left = part < placed ? piece.X : x;
            var head = cut == piece.To ? piece.Width : Measured(new Atom { Item = piece.Item, Type = piece.Type, From = piece.From, To = cut }).Width;
            var hyphen = Medium.Measuring(piece.Type.Face, piece.Type.Size, piece.Type.Features).Of("-").Width;
            if (left + head + hyphen > end + 0.01) continue;

            var index = part < placed ? atoms.LastIndexOf(piece, at) : at;
            if (part < placed) line.RemoveRange(begins + part + 1, line.Count - begins - part - 1);
            else
            {
                piece.X = x;
                line.Add(piece);
            }

            if (cut < piece.To) atoms.Insert(index + 1, Split(piece, cut));
            piece.Hyphen = hyphen;
            setting.Hyphenated = true;
            return index + 1;
        }

        return null;
    }

    /// <summary>Whether <paramref name="letters"/> are written all in capitals: none of them small.</summary>
    private static bool AllCapitals(ReadOnlySpan<char> letters)
    {
        foreach (var letter in letters)
            if (char.IsLower(letter)) return false;

        return true;
    }

    /// <summary>
    /// The stretches of room a line <paramref name="top"/> down the paragraph and <paramref name="height"/> tall is set in, onto <paramref name="into"/>,
    /// from the paragraph's start side, each within the paragraph's indents — the first from where the first line starts, unless something floating
    /// pushes it further in — and where down the paragraph that room next changes (<see cref="LineSetting.Below"/>). False where it leaves none wide
    /// enough to set words in, so the line moves down.
    /// </summary>
    private bool Roomed(LineSetting setting, double top, double height, List<(double Start, double End)> into)
    {
        into.Clear();
        var opening = setting.First ? setting.Start + setting.FirstLine : setting.Start;
        if (setting.Room is not { } room)
        {
            setting.Below = double.PositiveInfinity;
            into.Add((opening, setting.End));
            return true;
        }

        setting.Below = room.Free(top, height, setting.Width, setting.First, setting.Free);
        foreach (var (left, right) in setting.Free) into.Add(setting.RightToLeft ? (setting.Width - right, setting.Width - left) : (left, right));
        into.Sort(static (one, other) => one.Start.CompareTo(other.Start));

        var kept = 0;
        for (var at = 0; at < into.Count; at++)
        {
            var (start, end) = (Math.Max(into[at].Start, setting.Start), Math.Min(into[at].End, setting.End));
            if (kept == 0) start = into[at].Start <= setting.Start ? opening : Math.Max(into[at].Start, opening);
            if (end - start < DocxWrapping.Narrowest) continue;

            into[kept++] = (start, end);
        }

        into.RemoveRange(kept, into.Count - kept);
        if (into.Count > 0) return true;

        // Nothing keeps it off, the indents alone narrowing it: set within them however narrow.
        if (!double.IsPositiveInfinity(setting.Below)) return false;

        into.Add((opening, setting.End));
        return true;
    }

    /// <summary>Whether a line <paramref name="height"/> tall, standing where the line just set stands, has other room than it was set in.</summary>
    private bool Otherwise(LineSetting setting, double top, double height)
    {
        var below = setting.Below;
        var taller = new List<(double Start, double End)>();
        var found = this.Roomed(setting, top + setting.Gap, height, taller);
        setting.Below = below;
        return !found || !taller.SequenceEqual(setting.Rooms);
    }

    /// <summary>How tall a line holding only the paragraph's mark is — what a line is taken as tall as to find its room, before its words say.</summary>
    private double MarkHeight(DocxParagraph node, uint? behind)
    {
        var (above, below) = this.Metrics(types.Type(node.Mark, DocxScript.Ascii, behind));
        return Spaced(node.Look, above + below, above, above + below).Height;
    }

    /// <summary><paramref name="atoms"/> from where <paramref name="resume"/> says a line starts: the rest of a word cut there, and everything after it.</summary>
    private List<Atom> Resumed(List<Atom> atoms, DocxResume resume)
    {
        if (resume == default) return atoms;

        var at = Math.Min(resume.Atom, atoms.Count);
        if (at < atoms.Count && atoms[at].Item is DocxWordsInline && resume.From > atoms[at].From && resume.From < atoms[at].To) atoms[at] = Split(atoms[at], resume.From);
        return atoms.GetRange(at, atoms.Count - at);
    }

    /// <summary>
    /// How wide the widest piece of <paramref name="items"/> no line breaks comes to — a word, or a character of East Asian text: the narrowest a
    /// line can be and set them without cutting one.
    /// </summary>
    public double Widest(IReadOnlyList<DocxInline> items)
    {
        var widest = 0.0;
        foreach (var atom in Atoms(items, null))
            if (!atom.IsTab && atom.Break is null)
                widest = Math.Max(widest, atom.Width);

        return widest;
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

                case DocxStandInline:
                    atoms.Add(new Atom { Item = item, Type = types.Type(item.Look, DocxScript.Ascii, behind) });
                    break;

                case DocxTabInline or DocxPositionTabInline:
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

                case DocxRubyInline ruby:
                    atoms.Add(Ruby(ruby, behind));
                    break;
            }
        }

        // A word written as two runs, or in two scripts, is still one word: a line breaks inside it only where its letters would let it.
        for (var at = 0; at + 1 < atoms.Count; at++)
            if (atoms[at] is { Item: DocxWordsInline before } ending && atoms[at + 1] is { Item: DocxWordsInline after } starting
                && ending.To > ending.From && starting.To > starting.From
                && !char.IsWhiteSpace(before.Text[ending.To - 1]) && !char.IsWhiteSpace(after.Text[starting.From]))
                ending.BreaksAfter = Breaking(before.Text, ending.To, ending.From)
                                     || DocxTypesetting.ScriptOf(before.Text[ending.To - 1], before.Look.Fonts?.Hint) == DocxScript.EastAsia
                                     || DocxTypesetting.ScriptOf(after.Text[starting.From], after.Look.Fonts?.Hint) == DocxScript.EastAsia;

        for (var at = 0; at < atoms.Count; at++) atoms[at].Origin = at;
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

            var type = types.Type(words.Look, script, behind);
            if (type.SmallCapitals) CapitalPieces(words, type, at, spaces, end == at, atoms);
            else atoms.Add(Measured(new Atom { Item = words, Type = type, From = at, To = spaces, Space = end == at }));
            at = spaces;
        }
    }

    /// <summary>
    /// A word in small capitals, as Word sets it: the letters written in lower case drawn as capitals at the smaller size
    /// (<see cref="DocxTypesetting.SmallCapital"/>), every other character at the run's own — cut where the two meet, the pieces held together so
    /// no line breaks between them.
    /// </summary>
    private void CapitalPieces(DocxWordsInline words, DocxType type, int from, int to, bool space, List<Atom> atoms)
    {
        var text = words.Text;
        static bool Lower(char c) => char.ToUpperInvariant(c) != c;
        for (var at = from; at < to;)
        {
            var lower = Lower(text[at]);
            var end = at + 1;
            while (end < to && (Lower(text[end]) == lower || (!lower && text[end] == ' '))) end++;

            atoms.Add(Measured(new Atom
            {
                Item = words, Type = lower ? types.SmallCapital(type) : type, From = at, To = end, Space = space, BreaksAfter = end == to,
            }));
            at = end;
        }
    }

    private static bool Same(char c, DocxScript script, DocxWordsInline words)
    {
        var now = DocxTypesetting.ScriptOf(c, words.Look.Fonts?.Hint);
        return now == script || (now is DocxScript.Ascii or DocxScript.HighAnsi && script is DocxScript.Ascii or DocxScript.HighAnsi
                                 && words.Look.Fonts?.Ascii == words.Look.Fonts?.HighAnsi);
    }

    /// <summary>
    /// Whether a line may break inside a word at <paramref name="at"/>, as Word breaks one: after a hyphen or a dash written in it. A slash is no such
    /// place — Word keeps <c>and/or</c> and a path whole, and cuts one only where it is wider than its line.
    /// </summary>
    private static bool Breaking(string text, int at, int wordStart) => at > wordStart && text[at - 1] is '-' or '\u2010' or '\u2013' or '\u2014';

    private Atom Measured(Atom atom)
    {
        var words = (DocxWordsInline)atom.Item;
        atom.Text = Drawn(words.Text.AsSpan(atom.From, atom.To - atom.From), atom.Type);

        // Punctuation and spaces written in a right-to-left run read with it.
        var kind = BidiReordering.Of(atom.Text);
        atom.Kind = kind is BidiKind.Neutral && words.Look.RightToLeft == true ? BidiKind.RightToLeft : kind;
        var (width, advance) = Medium.Measuring(atom.Type.Face, atom.Type.Size, atom.Type.Features).Of(atom.Text);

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
        var measure = Medium.Measuring(atom.Type.Face, atom.Type.Size, atom.Type.Features);
        var fits = atom.From;
        for (var at = atom.From + 1; at <= atom.To; at++)
        {
            if (measure.Of(Drawn(words.Text.AsSpan(atom.From, at - atom.From), atom.Type)).Width > room) break;
            fits = at;
        }

        return fits;
    }

    private Atom Split(Atom atom, int at)
    {
        var rest = new Atom { Item = atom.Item, Type = atom.Type, From = at, To = atom.To, Origin = atom.Origin, BreaksAfter = atom.BreaksAfter };
        atom.To = at;
        atom.BreaksAfter = true;
        Measured(atom);
        return Measured(rest);
    }

    private void Label(DocxLabelInline label, uint? behind, List<Atom> atoms)
    {
        var type = types.Type(label.Look, DocxScript.Ascii, behind);
        var (width, advance) = Medium.Measuring(type.Face, type.Size, type.Features).Of(label.Label.Text);
        atoms.Add(new Atom
        {
            Item = label, Type = type, Text = label.Label.Text, Width = width, Advance = advance, Label = true, BreaksAfter = false,
            Kind = BidiReordering.Of(label.Label.Text),
        });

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

    /// <summary>A ruby as one atom: as wide as the wider of its base and its reading, of the base's look and the base's direction.</summary>
    private Atom Ruby(DocxRubyInline ruby, uint? behind)
    {
        var (baseWidth, bases) = RubySet(ruby.Base, behind);
        var (overWidth, _) = RubySet(ruby.Over, behind);
        var width = Math.Max(baseWidth, overWidth);
        var text = string.Concat(ruby.Base.Select(static words => words.Text));
        return new Atom
        {
            Item = ruby, Type = bases.Count > 0 ? bases[0].Type : types.Type(ruby.Look, DocxScript.EastAsia, behind), Text = text,
            Width = width, Advance = width, Kind = BidiReordering.Of(text),
        };
    }

    /// <summary>Words set one after another, each in its own look: how wide they come to, and each with its type and its shaped text.</summary>
    private (double Width, List<(DocxWordsInline Words, DocxType Type, IShapedText Glyphs)> Set) RubySet(IReadOnlyList<DocxWordsInline> words, uint? behind)
    {
        var set = new List<(DocxWordsInline, DocxType, IShapedText)>(words.Count);
        var width = 0.0;
        foreach (var each in words)
        {
            if (each.Text.Length == 0) continue;

            var type = types.Type(each.Look, DocxTypesetting.ScriptOf(each.Text[0], each.Look.Fonts?.Hint), behind);
            var glyphs = Medium.Shape(Drawn(each.Text, type), type.Face, type.Size, type.Ink, features: type.Features);
            set.Add((each, type, glyphs));
            width += glyphs.WidthWithSpace;
        }

        return (width, set);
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

    private DocxLine Laid(LineSetting setting, List<Atom> atoms, bool last, string? breaks, DocxResume resume)
    {
        var (paragraph, node, width, behind) = (setting.Paragraph, setting.Node, setting.Width, setting.Behind);
        var look = node.Look;



        var drawn = atoms.Where(atom => atom.Break is null).ToList();

        // The metrics of every look on the line, and of the paragraph's mark for a line holding nothing — or only what takes no height in it: what
        // floats, anchored there, and a tab to a place on the line.
        var standing = drawn.Where(atom => atom.Item is not (DocxAnchorInline or DocxPositionTabInline)).ToList();
        // The text's own height is kept apart: a line spaced as a multiple is that much taller than its text, whatever else stands on it.
        var ascent = 0.0;
        var descent = 0.0;
        var text = 0.0;
        var tallest = 0.0;
        foreach (var atom in standing.Count > 0 ? standing : [new Atom { Item = new DocxTabInline(paragraph, node.Mark), Type = types.Type(node.Mark, DocxScript.Ascii, behind) }])
        {
            var (above, below) = Metrics(atom.Type);

            // A list's label raises its line by how far its characters reach above it, but how far they hang below is never counted:
            // Word's lines are as deep as their text's. A label drawing nothing — none, or the room after it — raises nothing.
            if (atom.Label)
            {
                if (atom.Text.Trim().Length == 0) continue;

                ascent = Math.Max(ascent, above + Math.Max(0, atom.Type.Lift));
                text = Math.Max(text, above);
                continue;
            }

            text = Math.Max(text, above + below);
            if (atom.Item is DocxObjectInline drawnObject)
            {
                tallest = Math.Max(tallest, drawnObject.Height);
                ascent = Math.Max(ascent, drawnObject.Height);
                descent = Math.Max(descent, drawnObject.Depth);
                continue;
            }

            ascent = Math.Max(ascent, above + Math.Max(0, atom.Type.Lift));
            descent = Math.Max(descent, below - Math.Min(0, atom.Type.Lift));

            // A reading over its base makes room for itself above the line's words.
            if (atom.Item is DocxRubyInline ruby)
                foreach (var (_, type, _) in RubySet(ruby.Over, behind).Set)
                    ascent = Math.Max(ascent, DocxUnits.Dip(ruby.Raise) + Metrics(type).Above);
            }

        // A line holding only a label — or nothing — is as deep as the paragraph's mark, or the break it ends at.
        if (drawn.All(static atom => atom.Label) && drawn.Count > 0)
        {
            var (above, below) = Metrics(types.Type(node.Mark, DocxScript.Ascii, behind));
            ascent = Math.Max(ascent, above);
            descent = Math.Max(descent, below);
            text = Math.Max(text, above + below);
        }

        if (atoms.Count > 0 && atoms[^1].Break is not null && drawn.Count == 0)
        {
            var (above, below) = Metrics(atoms[^1].Type);
            ascent = Math.Max(ascent, above);
            descent = Math.Max(descent, below);
            text = Math.Max(text, above + below);
        }

        var natural = ascent + descent;
        var (height, stands) = Spaced(look, natural, ascent, Math.Min(text, natural));

        // A line moved down past what left it no room stands that much lower in a line that much taller.
        height += setting.Gap;
        stands = stands with { Lead = setting.Gap, Drawn = tallest > 0 && tallest >= ascent };
        var baseline = stands.In(height);

        // Alignment: in each stretch of room the line has, the room left shared out as the paragraph says — every stretch but the line's last full.
        // A line holding only something that stands on its line as it says itself — a display formula — is set as it says.
    var justification = drawn is [{ Item: DocxObjectInline { Justification: { } own } }] ? own : look.Justification ?? "left";
        var reach = drawn.Count == 0 ? setting.Rooms[0].Start : TrimmedEnd(drawn);
        var shifts = new double[setting.Opens.Count];
        for (var spot = 0; spot < setting.Opens.Count; spot++)
        {
            var upTo = spot + 1 < setting.Opens.Count ? setting.Opens[spot + 1] : atoms.Count;
            var inRoom = atoms.GetRange(setting.Opens[spot], upTo - setting.Opens[spot]).Where(atom => atom.Break is null).ToList();
            var (start, end) = setting.Rooms[spot];
            var room = end - (inRoom.Count == 0 ? start : TrimmedEnd(inRoom));
            shifts[spot] = justification switch
            {
                "center" => Math.Max(0, room) / 2,
                "right" or "end" => Math.Max(0, room),
                _ => 0,
            };

            // A stretch that took a word by squeezing its spaces is narrowed back into its room — its line's last stretch too, as Word sets it.
            var ends = spot == setting.Opens.Count - 1;
            var widen = room < 0 ? (setting.Squeezes ? room : 0)
                      : justification is "both" or "distribute" && (!ends || ((!last || justification == "distribute") && breaks is null)) ? room : 0;
            Justified(inRoom, widen, shifts[spot]);
        }

        // Laid out as written from the paragraph's start; now set in the order the line is read, from its right in a right-to-left paragraph.
        var rightToLeft = look.RightToLeft == true;
        Directed(drawn, rightToLeft, width);
        double Standing(double x) => rightToLeft ? width - x : x;

        var build = new LayoutBuilder(Medium);
        build.Open(breaks is null ? DocxPieceKinds.Line : DocxPieceKinds.Line + ":" + breaks, stops: LayoutStops.None);
        build.Reserves(0, height);

        // Where the line's baseline stands, for what is set beside it: its number, where its section numbers lines. It draws nothing.
        build.Open(DocxPieceKinds.Baseline, null, new LayoutPoint(0, baseline), LayoutStops.None);
        build.Close();

        foreach (var segment in Segments(drawn))
            Segment(build, segment, baseline, behind);

        // The hyphen a line breaking a word ends with, after its letters — drawn, not written: nothing in the document stands for it.
        if (drawn.Find(atom => atom.Hyphen > 0) is { } broken)
        {
            var hyphen = Medium.Shape("-", broken.Type.Face, broken.Type.Size, broken.Type.Ink, features: broken.Type.Features);
            var left = broken.Kind == BidiKind.RightToLeft ? broken.X - broken.Hyphen : broken.X + broken.Width;
            build.Open(DocxPieceKinds.Words, at: new LayoutPoint(left, baseline - hyphen.Baseline - broken.Type.Lift), stops: LayoutStops.None);
            build.Draw(new TextMark(hyphen, default, broken.Type.Ink));
            build.Close();
        }

        // A break draws nothing, and is somewhere to stand either side of; it ends the line, in its last stretch of room.
        foreach (var atom in atoms)
        {
            if (atom.Break is null || atom.Item.Part is null) continue;

            build.Open(DocxPieceKinds.Break, atom.Item.Part, new LayoutPoint(Standing(atom.X + shifts[^1]), 0), LayoutStops.Both);
            build.Covers(new LayoutRect(0, 0, 0.5, height));
            build.Close();
        }

        // A line holding nothing is still somewhere to stand: at the paragraph's end, where its words would be written.
        if (atoms.Count == 0) Empty(build, paragraph, node, Standing(setting.Rooms[0].Start + shifts[0]), height, behind);

        build.Covers(new LayoutRect(0, 0, Math.Max(setting.End, 1), height));
        build.Close();

        var tree = build.Seal();
        stands.Stands(tree);
        return new DocxLine(tree, height, baseline, breaks, resume, reach);
    }

    /// <summary>How far each type reaches above and below its baseline, once measured.</summary>
    private readonly Dictionary<DocxType, (double, double)> _metrics = [];

    /// <summary>
    /// How far <paramref name="type"/>'s face reaches above its baseline at its size and how far below, read off one space set in it — the gap the
    /// face asks for between lines all above, as Word stands it.
    /// </summary>
    private (double Above, double Below) Metrics(DocxType type)
    {
        if (_metrics.TryGetValue(type, out var known)) return known;

        var space = Medium.Shape(" ", type.Face, type.Size, type.Ink);
        var under = types.LineGap(type.Face) * type.Size / 2;
        return _metrics[type] = (space.Baseline + under, space.Height - space.Baseline - under);
    }

    /// <summary>
    /// How tall a line of <paramref name="natural"/> height comes to by the paragraph's line spacing, and how its baseline stands in it. Spaced as a
    /// multiple, the line gains that multiple of its <paramref name="text"/>'s height, less the text's own — a picture on the line is as tall as
    /// it is, as Word sets it, and only the words' line is spaced — all of it below the words. At least so tall, what it gains is above them; exactly
    /// so tall, its baseline stands four fifths of the way down whatever its words reach.
    /// </summary>
    private static (double Height, DocxStanding Stands) Spaced(DocxParagraphLook look, double natural, double ascent, double text)
    {
        var line = look.Line ?? 1;
        switch (look.LineRule ?? "auto")
        {
            case "exact":
                var exact = DocxUnits.Dip(line);
                return (exact, new DocxStanding(exact * 0.8, exact * 0.2, 0));

            case "atLeast":
                var least = Math.Max(DocxUnits.Dip(line), natural);
                return (least, new DocxStanding(ascent + (least - natural), natural - ascent, 0));

            default:
                var spacing = text * (Math.Max(line, 0.06) - 1);
                return (natural + spacing, new DocxStanding(ascent, natural - ascent, spacing));
        }
    }

    private static double TrimmedEnd(List<Atom> drawn)
    {
        var last = drawn[^1];
        if (last.Space || last.IsTab) return last.X + (last.IsTab ? last.Advance : 0);

        return last.X + last.Width + last.Hyphen;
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

    /// <summary>
    /// Sets a line's atoms in the order it is read, as Word does: on any line, right-to-left words read from the right — a number among them
    /// keeping its digits' order, left-to-right words among them theirs — and a right-to-left paragraph's whole line from its right, against
    /// its start there, mirrored across the <paramref name="width"/> it is set in. Each atom keeps the room it was given laid out as written —
    /// its words, the spaces after them and what justifying added — and the spaces stand between words as they read; tabs stand where their
    /// stops say, and what is between them is set within the room between them.
    /// </summary>
    private static void Directed(List<Atom> drawn, bool rightToLeft, double width)
    {
        if (!rightToLeft && !drawn.Exists(atom => atom.Kind is BidiKind.RightToLeft)) return;

        var start = 0;
        for (var at = 0; at <= drawn.Count; at++)
        {
            if (at < drawn.Count && !drawn[at].IsTab) continue;

            if (at > start) Reordered(drawn, start, at, rightToLeft, width);
            if (at < drawn.Count && rightToLeft) drawn[at].X = width - drawn[at].X - drawn[at].Width;
            start = at + 1;
        }
    }

    /// <summary>The atoms from <paramref name="start"/> up to <paramref name="end"/>, none a tab, set in the order they are read.</summary>
    private static void Reordered(List<Atom> drawn, int start, int end, bool rightToLeft, double width)
    {
        // Each atom's words, then the room after them up to the next — a neutral, read as what is either side of it reads.
        var kinds = new List<BidiKind>((end - start) * 2);
        var rooms = new List<double>((end - start) * 2);
        var owners = new List<int>((end - start) * 2);
        for (var at = start; at < end; at++)
        {
            var atom = drawn[at];
            var room = at + 1 < end ? drawn[at + 1].X - atom.X : atom.Advance;
            var ink = Math.Clamp(atom.Width, 0, Math.Max(room, 0));
            kinds.Add(atom.Kind);
            rooms.Add(ink);
            owners.Add(at);
            if (room - ink > 0.01)
            {
                kinds.Add(BidiKind.Neutral);
                rooms.Add(room - ink);
                owners.Add(-1);
            }
        }

        var left = drawn[start].X;
        var whole = 0.0;
        foreach (var room in rooms) whole += room;

        var x = rightToLeft ? width - (left + whole) : left;
        foreach (var piece in BidiReordering.Order(BidiReordering.LevelsWritten(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(kinds), rightToLeft)))
        {
            if (owners[piece] >= 0) drawn[owners[piece]].X = x;
            x += rooms[piece];
        }
    }

    /// <summary>
    /// Sets what a line holds after the right, centre or decimal tab at <paramref name="at"/> — up to its next tab or break, nothing yet standing past
    /// that — against the tab's stop, and says how far it moved: back into the room the tab leaves before it, and no further. What
    /// is centred on a stop too near the line's <paramref name="end"/> to hold half of it is moved back until it ends there.
    /// </summary>
    private static double Tabbed(List<Atom> atoms, int at, double end)
    {
        var tab = atoms[at];
        var kind = tab.Text.Split('|')[0];

        var next = atoms.FindIndex(at + 1, atom => atom.IsTab || atom.Break is not null);
        var upTo = next < 0 ? atoms.Count : next;
        if (upTo == at + 1) return 0;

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
            "center" => Math.Max(width / 2, width - Math.Max(0, end - tab.X - tab.Width)),
            "decimal" => point >= 0 ? point : width,
            _ => 0,
        };

        var by = -Math.Min(tab.Width, before);
        tab.Width = tab.Advance = tab.Width + by;
        for (var after = at + 1; after < atoms.Count; after++) atoms[after].X += by;
        return by;
    }

    /// <summary>
    /// Where the position tab <paramref name="tab"/> reaches in <paramref name="setting"/>'s paragraph, measured as a stop is: the margins the paragraph
    /// stands between, whatever its indents, or the indents where it says so.
    /// </summary>
    private static (double At, string Kind, string Leader) Positioned(DocxPositionTabInline tab, LineSetting setting)
    {
        var (start, end) = tab.WithinIndents ? (setting.Start, setting.End) : (0, setting.Width);
        var at = tab.Alignment switch { "right" => end, "center" => (start + end) / 2, _ => start };
        return (at, tab.Alignment, tab.Leader);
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

    private void Segment(LayoutBuilder build, Stretch segment, double baseline, uint? behind)
    {
        var first = segment.Atoms[0];
        switch (first.Item)
        {
            case DocxWordsInline words:
                Words(build, words, segment.Atoms, baseline);
                break;

            case DocxStandInline stand:
                Stand(build, stand, first, baseline);
                break;

            case DocxRubyInline ruby:
                Ruby(build, ruby, first, baseline, behind);
                break;

            case DocxLabelInline when !first.IsTab:
                Label(build, first, baseline);
                break;

            case DocxTabInline or DocxPositionTabInline or DocxLabelInline when first.IsTab:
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

    /// <summary>A run's empty text: nothing drawn, and somewhere to stand on the line, inside it, where what is typed is written.</summary>
    private void Stand(LayoutBuilder build, DocxStandInline stand, Atom atom, double baseline)
    {
        var glyphs = Medium.Shape(string.Empty, atom.Type.Face, atom.Type.Size, atom.Type.Ink);
        build.Open(DocxPieceKinds.Mark, new PartSlice(stand.Text, stand.At, 0), new LayoutPoint(atom.X, baseline - glyphs.Baseline - atom.Type.Lift), LayoutStops.Before);
        build.Words(new LayoutWords(glyphs, default, Maps: true, Writes: false, new LayoutLetters([], [])));
        build.Covers(new LayoutRect(0, 0, 1, glyphs.Height));
        build.Close();
    }

    /// <summary>
    /// A ruby: its base on the line, centred in its atom, and its reading over it, set across the atom as the ruby says — to its start or end,
    /// centred, or spread: its letters spread to the atom's edges (<c>distributeLetter</c>), or with half a gap at either end
    /// (<c>distributeSpace</c>). Both keep their letters' places in what is written.
    /// </summary>
    private void Ruby(LayoutBuilder build, DocxRubyInline ruby, Atom atom, double baseline, uint? behind)
    {
        var (baseWidth, bases) = RubySet(ruby.Base, behind);
        var x = atom.X + ((atom.Width - baseWidth) / 2);
        foreach (var (words, type, glyphs) in bases)
        {
            RubyWords(build, words, 0, words.Text.Length, glyphs, type, new LayoutPoint(x, baseline - glyphs.Baseline - type.Lift));
            x += glyphs.WidthWithSpace;
        }

        var (overWidth, overs) = RubySet(ruby.Over, behind);
        var raised = baseline - DocxUnits.Dip(ruby.Raise);
        var spare = Math.Max(0, atom.Width - overWidth);
        var letters = overs.Sum(static over => over.Words.Text.Length);

        if (ruby.Align is "distributeLetter" or "distributeSpace" && letters > 1 && spare > 0.01)
        {
            var gap = ruby.Align == "distributeLetter" ? spare / (letters - 1) : spare / letters;
            x = atom.X + (ruby.Align == "distributeLetter" ? 0 : gap / 2);
            foreach (var (words, type, _) in overs)
                for (var at = 0; at < words.Text.Length; at++)
                {
                    var glyph = Medium.Shape(Drawn(words.Text.AsSpan(at, 1), type), type.Face, type.Size, type.Ink);
                    RubyWords(build, words, at, at + 1, glyph, type, new LayoutPoint(x, raised - glyph.Baseline));
                    x += glyph.WidthWithSpace + gap;
                }

            return;
        }

        x = atom.X + ruby.Align switch
        {
            "left" => 0,
            "right" or "rightVertical" => spare,
            _ => spare / 2,
        };
        foreach (var (words, type, glyphs) in overs)
        {
            RubyWords(build, words, 0, words.Text.Length, glyphs, type, new LayoutPoint(x, raised - glyphs.Baseline));
            x += glyphs.WidthWithSpace;
        }
    }

    /// <summary>The letters of <paramref name="words"/> from <paramref name="from"/> up to <paramref name="to"/>, shaped as <paramref name="glyphs"/>, drawn at <paramref name="at"/>.</summary>
    private static void RubyWords(LayoutBuilder build, DocxWordsInline words, int from, int to, IShapedText glyphs, DocxType type, LayoutPoint at)
    {
        build.Open(DocxPieceKinds.Words, words.Part, at, LayoutStops.Both);
        build.Draw(new TextMark(glyphs, default, type.Ink));
        build.Words(new LayoutWords(glyphs, default, Maps: true, Writes: false, new LayoutLetters(words.From[from..to], words.To[from..to])));
        build.Close();
    }

    private void Words(LayoutBuilder build, DocxWordsInline words, List<Atom> atoms, double baseline)
    {
        var from = atoms[0].From;
        var to = atoms[^1].To;
        var type = atoms[0].Type;
        var text = Drawn(words.Text.AsSpan(from, to - from), type);

        // Its letters drawn as wide as the run's scale says (w:w), the room after each as its spacing says (w:spacing) — that room drawn through the
        // scale too, so it is shaped as much narrower as the scale widens it.
        var scale = type.Look.Stretch ?? 1;
        var glyphs = Medium.Shape(text, type.Face, type.Size, type.Ink, letterSpacing: DocxUnits.Dip(type.Look.Spacing ?? 0) / scale, features: type.Features);
        var at = new LayoutPoint(atoms[0].X, baseline - glyphs.Baseline - type.Lift);

        var letters = new LayoutLetters(words.From[from..to], words.To[from..to]);

        if (Math.Abs(scale - 1) < 0.001) build.Open(DocxPieceKinds.Words, words.Part, at, LayoutStops.Both);
        else
        {
            var scaled = new LayoutPaint([Medium.Turn(LayoutMatrix.Scaling(scale, 1))]);
            var reach = LayoutRect.Transform(new LayoutRect(0, 0, glyphs.WidthWithSpace, glyphs.Height), scaled.Turn![0].Matrix);
            build.Open(DocxPieceKinds.Words, words.Part, at, LayoutStops.Both, gathers: false, paints: scaled);
            build.Covers(reach);
            build.Occupies(Medium.Rectangle(reach));
        }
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
        var glyphs = Medium.Shape(atom.Text.Length == 0 ? " " : atom.Text, atom.Type.Face, atom.Type.Size, atom.Type.Ink, features: atom.Type.Features);
        var label = ((DocxLabelInline)atom.Item).Label;

        // A label stands against where the item's first line starts as its level justifies it.
        var x = label.Justification switch
        {
            "center" => atom.X - (atom.Width / 2),
            "right" or "end" => atom.X - atom.Width,
            _ => atom.X,
        };

        build.Open(DocxPieceKinds.Label, null, new LayoutPoint(x, baseline - glyphs.Baseline - atom.Type.Lift), LayoutStops.None);

        // Highlighted or shaded as its paragraph's mark is, behind the label alone: the room after it is not.
        if (atom.Type.Wash is { } wash) build.Draw(new WashMark(new LayoutRect(0, 0, glyphs.WidthWithSpace, glyphs.Height), types.Ink(wash)));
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

    /// <summary>Where a line holding nothing is stood on: at the paragraph's end, where its words would be written.</summary>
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
