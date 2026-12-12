using System.Globalization;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;
using Nexaflow.Markdown.Hyphenation;

namespace Nexaflow.Markdown.Layout.Odt;

public sealed partial class OdtBuilder
{
    /// <summary>What a run of a paragraph is: words, a tab, a line broken, or something laid as a box standing in the line.</summary>
    private enum RunKind
    {
        Words,
        Tab,
        Break,
        Inset,
    }

    /// <summary>How a run stands among tracked changes.</summary>
    private enum Marking
    {
        None,
        Inserted,
        Deleted,
    }

    /// <summary>A field saying something of the page it stands on: the page's number — this page's, the one before or after, moved on by some — or how many pages there are.</summary>
    private sealed record PageField(bool Count, string Select, int Adjust)
    {
        /// <summary>What it says on page <paramref name="number"/> of <paramref name="count"/>.</summary>
        public string Said(int number, int count) =>
            (Count ? count : Select switch { "previous" => number - 1, "next" => number + 1, _ => number } + Adjust).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// One run of a paragraph, gathered from its tree: what is drawn, the part it is drawn from, how it is set, and whether each of its letters
    /// is a letter written (<paramref name="Maps"/>) or it stands for its part whole.
    /// </summary>
    private sealed record Run(RunKind Kind, string Text, ISourcePart Part, OdtRunLook Look, bool Maps)
    {
        public string? Link { get; init; }

        public Marking Marking { get; init; }

        /// <summary>A box standing in the line: its tree, its size, and how far down it its baseline is.</summary>
        public LayoutTree? Inset { get; init; }

        public double InsetWidth { get; init; }

        public double InsetHeight { get; init; }

        public double InsetBaseline { get; init; }

        /// <summary>The footnotes it cites, which go to the page its line lands on.</summary>
        public List<OdtSlice>? Notes { get; init; }

        /// <summary>Frames anchored where it stands, placed from the top of its line.</summary>
        public List<OdtFloat>? Floats { get; init; }

        /// <summary>What it says while pointed at — a comment's words, a change's author.</summary>
        public string? Tip { get; init; }

        /// <summary>For a tab a list sets after its label, the stop it reaches: the list's own, from where the paragraph's words start.</summary>
        public double? Stop { get; init; }

        /// <summary>Whether it is what leads a paragraph rather than its words: its label, a note's number.</summary>
        public bool Leads { get; init; }

        /// <summary>For a page number or the page count, what it says on the page it lands on — set as that page is laid.</summary>
        public PageField? Field { get; init; }
    }

    /// <summary>
    /// One stretch of a run set on a line: the run, which of its characters — none, for a tab or a box — and how far along the line it was
    /// measured to stand, which is where what is anchored in it goes.
    /// </summary>
    private readonly record struct Piece(int Run, int Start, int End, double X = 0);

    /// <summary>A tab set on a line: where it stands among the line's pieces, its stop and kind, and what fills the room to it.</summary>
    private sealed record TabSet(int At, double Stop, OdtTabKind Kind, char Decimal, string? Leader);

    /// <summary>A line of a paragraph as it was broken: its pieces, where it starts and how much room it has, and whether a break ended it.</summary>
    private sealed class Line
    {
        public List<Piece> Pieces { get; } = [];

        public List<TabSet> Tabs { get; } = [];

        public double Start { get; set; }

        public double Room { get; set; }

        public double Top { get; set; }

        public bool Broken { get; set; }

        /// <summary>The look of the hyphen it ends with, where it breaks a word hyphenated; null where it ends between words.</summary>
        public OdtRunLook? Hyphen { get; set; }

        public double Width { get; set; }
    }

    /// <summary>A frame anchored to a paragraph, placed from the paragraph's top, and the room it keeps text out of.</summary>
    private sealed record Anchored(OdtFloat Drift, string Wrap);

    // ── A paragraph ─────────────────────────────────────────────────────────

    /// <summary>
    /// <paramref name="paragraph"/> laid at <paramref name="width"/>: a slice for each of its lines, each with its words set and broken where
    /// they fit, its box drawn round them, and the room above the first and below the last — the first carrying what breaks before it and the
    /// rules for keeping its lines together.
    /// </summary>
    private List<OdtSlice> Paragraph(ContentPart paragraph, double width, Run? lead = null, string? said = null, OdtParagraphLook? given = null)
    {
        var element = Element(paragraph);
        var look = given ?? element.Worked as OdtParagraphLook ?? new OdtParagraphLook();
        var box = look.Box;
        var k = K;

        var runs = new List<Run>();
        var anchored = new List<Anchored>();
        if (lead is not null)
        {
            // A note's number leads its words, which a tab takes on to where the paragraph's lines start: past the number, its first line hanging.
            runs.Add(lead with { Leads = true });
            runs.Add(new Run(RunKind.Tab, string.Empty, lead.Part, lead.Look, Maps: false) { Stop = 0, Leads = true });
        }
        // A label is set where it says something: its words, or the picture it is.
        if (look.Label is { } label && (label.Text.Length > 0 || label.Picture is not null))
        {
            runs.Add(Labelled(label, paragraph) with { Leads = true });

            // What stands between the label and the words: a tab to the list's stop, a space, or nothing.
            if (label.Place.Gap == OdtLabelGap.Tab)
                runs.Add(new Run(RunKind.Tab, string.Empty, Inside(paragraph), label.Run, Maps: false)
                {
                    Stop = label.Place.TabStop is { } stop ? (stop - (look.OwnIndent ? box.MarginLeft : label.Place.Indent)) * K : null,
                });
            else if (label.Place.Gap == OdtLabelGap.Space)
                runs.Add(new Run(RunKind.Words, " ", Inside(paragraph), label.Run, Maps: false));
        }
        // What it says, or the words it is to show in their place — a cell's value — set in its look.
        if (said is null) Gather(paragraph, look.Run, Marking.None, null, runs, anchored, width, look.Box.Background);
        else runs.Add(new Run(RunKind.Words, said, Inside(paragraph), look.Run, Maps: false));
        Upright(runs);

        // Where its lines stand: the list's place where a list labels it, else — or where it says its own indents — its own margins and first line.
        var (indent, first) = look.Label is { } placed && !look.OwnIndent
            ? (placed.Place.Indent * k, placed.Place.FirstLine * k)
            : (box.MarginLeft * k, (look.AutoFirstLine ? look.Run.Size : look.FirstLine) * k);

        var inset = ((box.BorderLeft?.Width ?? 0) + box.PaddingLeft) * k;
        var outset = ((box.BorderRight?.Width ?? 0) + box.PaddingRight) * k;
        var right = box.MarginRight * k;
        // However narrow, a line is set: a word wider than it goes on a letter at a time, as a narrow cell's do.
        var room = Math.Max(width - indent - right - inset - outset, k);

        if (Dropped(look, runs, indent + inset, box.PaddingTop * k) is { } dropped) anchored.Insert(0, new Anchored(dropped, "right"));

        var lines = Break(runs, look, room, first, anchored, width, indent + inset);

        var slices = Set(paragraph, look, runs, lines, width, indent, inset, outset, right, anchored);

        if (slices.Count > 0)
        {
            slices[0].Before = box.MarginTop * k;
            slices[0].BreakBefore = look.BreakBefore;
            slices[0].Master = look.MasterPage;
            slices[0].PageNumber = look.PageNumber;
            slices[^1].After = box.MarginBottom * k;
            slices[^1].BreakAfter = look.BreakAfter;

            // The lines a paragraph keeps together, at its start and at its end, and the paragraph after it where it keeps with that.
            var count = slices.Count;
            for (var at = 0; at < count - 1; at++)
                slices[at].KeepWithNext = look.KeepTogether || at < look.Orphans - 1 || at >= count - look.Widows;

            slices[^1].KeepWithNext = look.KeepWithNext;
        }

        return slices;
    }

    /// <summary>The label a list or the outline sets before a paragraph's words, as a run standing for the paragraph's opening.</summary>
    private Run Labelled(OdtLabel label, ContentPart paragraph)
    {
        if (label.Picture is { } named && Document.Pictures.TryGetValue(named, out var picture) && label.PictureSize is var (w, h))
        {
            var tree = Pictured(picture, w * K, h * K, paragraph);
            var baseline = label.PictureAlign switch
            {
                "middle" or "center" => (h * K / 2) + (Size(label.Run) * 0.3),
                "top" => Size(label.Run) * 0.8,
                _ => h * K,
            };

            return new Run(RunKind.Inset, string.Empty, Inside(paragraph), label.Run, Maps: false) { Inset = tree, InsetWidth = w * K, InsetHeight = h * K, InsetBaseline = baseline };
        }

        return new Run(RunKind.Words, label.Text, Inside(paragraph), label.Run, Maps: false);
    }

    /// <summary>
    /// Words turned in their line set as a box of their own: as wide as they are tall, as tall as they are long, their middle on the line's —
    /// the line grown to hold them, as a word processor grows it.
    /// </summary>
    private void Upright(List<Run> runs)
    {
        for (var at = 0; at < runs.Count; at++)
        {
            var run = runs[at];
            if (run.Kind != RunKind.Words || run.Look.Turned == 0 || run.Text.Length == 0) continue;

            // The words turned together stand together, one box: every run after it set alike is taken into it.
            while (at + 1 < runs.Count && runs[at + 1] is { Kind: RunKind.Words } next && next.Look == run.Look && next.Link == run.Link)
            {
                run = run with { Text = run.Text + next.Text };
                runs.RemoveAt(at + 1);
            }

            var ink = Inked(run.Look, null);
            var glyphs = Medium.Shape(run.Text, Face(run.Look), Size(run.Look), ink);
            var (length, tall) = (Math.Max(glyphs.Width, 1), Math.Max(glyphs.Height, 1));

            // Ninety degrees reads upwards, from its foot; two hundred and seventy downwards, from its head.
            var turn = run.Look.Turned == 90
                ? LayoutMatrix.Rotation(-90) * LayoutMatrix.Translation(0, length)
                : LayoutMatrix.Rotation(90) * LayoutMatrix.Translation(tall, 0);

            var into = new LayoutBuilder(Medium);
            into.Open(OdtPieceKinds.Box, run.Part, stops: LayoutStops.None);
            into.Open(OdtPieceKinds.Words, run.Part, stops: LayoutStops.None, paints: new LayoutPaint([Medium.Turn(turn)]));
            into.Draw(new TextMark(glyphs, default, ink));
            into.Close();
            into.Covers(new LayoutRect(0, 0, tall, length));
            into.Close();

            runs[at] = new Run(RunKind.Inset, string.Empty, run.Part, run.Look, Maps: false)
            {
                Inset = into.Seal(), InsetWidth = tall, InsetHeight = length, InsetBaseline = (length / 2) + (Size(run.Look) * 0.3),
                Link = run.Link, Marking = run.Marking,
            };
        }
    }

    /// <summary>
    /// The letters a paragraph drops into its first lines — cut off the front of its first words — as a frame anchored at its start, which its
    /// first lines run beside: set so their tops stand at the first line's capitals and their foot on the baseline of the last line they drop
    /// into. Null where it drops none.
    /// </summary>
    private OdtFloat? Dropped(OdtParagraphLook look, List<Run> runs, double x, double top)
    {
        if (look.DropCap is not { } drop) return null;

        var first = runs.FindIndex(run => run is { Kind: RunKind.Words, Leads: false } && run.Text.Trim().Length > 0);
        if (first < 0) return null;

        var run = runs[first];
        var text = run.Text;
        var length = drop.Word ? (text.IndexOf(' ') is var space and > 0 ? space : text.Length) : Math.Min(Math.Max(drop.Length, 1), text.Length);

        var letters = run with { Text = text[..length], Part = run.Maps ? new PartSlice(run.Part, 0, length) : run.Part };
        if (length < text.Length) runs[first] = run with { Text = text[length..], Part = run.Maps ? new PartSlice(run.Part, length, text.Length - length) : run.Part };
        else runs.RemoveAt(first);

        // Each line about as tall as its letters by the paragraph's line height; the capitals three tenths short of their size.
        var plain = Medium.Shape(" ", Face(look.Run), Size(look.Run), Ink(Black));
        var line = plain.Height * (look.LineHeight.Kind == OdtLineHeightKind.Proportional ? look.LineHeight.Value : 1);
        var size = ((drop.Lines - 1) * line / 0.7) + Size(look.Run);
        var glyphs = Medium.Shape(letters.Text, Face(letters.Look), size, Inked(letters.Look, look.Box.Background));
        var baseline = top + plain.Baseline + ((drop.Lines - 1) * line);

        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Label, stops: LayoutStops.None);
        LayoutText.Words(into, glyphs, new LayoutPoint(0, baseline - glyphs.Baseline), double.PositiveInfinity, LayoutAlign.Left, letters.Part,
                         OdtPieceKinds.Words, maps: letters.Maps, writes: !letters.Maps, ink: Inked(letters.Look, look.Box.Background));
        into.Close();

        return new OdtFloat(into.Seal(), x, 0, glyphs.WidthWithSpace + (drop.Distance * K), drop.Lines * line, OnPage: false, Behind: false, Page: null);
    }

    // ── Gathering ───────────────────────────────────────────────────────────

    /// <summary>The runs <paramref name="holder"/>'s pieces come to, each set as the span it is in says, in the order written.</summary>
    private void Gather(ContentPart holder, OdtRunLook look, Marking marking, string? link, List<Run> runs, List<Anchored> anchored, double width,
                        uint? behind)
    {
        foreach (var part in holder.Children)
        {
            if (part.Derived || part.Kind == OdtKinds.Tag) continue;

            switch (part.Kind)
            {
                case OdtKinds.Words:
                    Worded(part, part.Text, look, marking, link, runs);
                    continue;

                case OdtKinds.Gap when part.Role != Roles.Silent:
                    runs.Add(new Run(RunKind.Words, " ", part, look, Maps: part.Length == 1) { Marking = marking, Link = link });
                    continue;

                case OdtKinds.Reference:
                    runs.Add(new Run(RunKind.Words, Cased(ResolveNames.Spelled(part.Node), look.Case), part, look, Maps: false) { Marking = marking, Link = link });
                    continue;

                case OdtKinds.CData:
                    runs.Add(new Run(RunKind.Words, part.Text[9..^3], part, look, Maps: false) { Marking = marking, Link = link });
                    continue;
            }

            if (part.Node is not OdtElementNode element) continue;

            var name = element.Name;

            if (name == Text.Span)
            {
                var own = element.Worked as OdtRunLook ?? look;
                if (!own.Hidden) Gather(part, own, marking, link, runs, anchored, width, behind);
            }
            else if (name == Text.A)
            {
                var own = element.Worked as OdtRunLook ?? look;
                if (!own.Hidden) Gather(part, own, marking, element[Xlink.Href] ?? link, runs, anchored, width, behind);
            }
            else if (name == Text.S)
            {
                var count = int.TryParse(element[Text.C], out var c) ? Math.Clamp(c, 1, 1000) : 1;
                runs.Add(new Run(RunKind.Words, new string(' ', count), part, look, Maps: false) { Marking = marking, Link = link });
            }
            else if (name == Text.Tab)
            {
                runs.Add(new Run(RunKind.Tab, string.Empty, part, look, Maps: false) { Marking = marking });
            }
            else if (name == Text.LineBreak)
            {
                runs.Add(new Run(RunKind.Break, string.Empty, part, look, Maps: false));
            }
            else if (name == Text.ChangeStart)
            {
                // Shown only where the document shows its changes: else what was inserted is its text like any other.
                marking = Document.Settings.ShowsChanges
                          && Document.Changes.TryGetValue(element[Text.ChangeId] ?? string.Empty, out var change) && change.Kind == OdtChangeKind.Insertion
                    ? Marking.Inserted
                    : marking;
            }
            else if (name == Text.ChangeEnd)
            {
                marking = Marking.None;
            }
            else if (name == Text.Change)
            {
                // What was deleted is drawn struck through where the document shows its changes, and not at all where it shows what they leave.
                if (Document.Settings.ShowsChanges
                    && Document.Changes.TryGetValue(element[Text.ChangeId] ?? string.Empty, out var change) && change is { Kind: OdtChangeKind.Deletion, Taken: { } taken })
                {
                    var words = string.Join(' ', taken.Elements.Where(held => held.Is(Text.P) || held.Is(Text.H)).Select(OdtWords.Of));
                    if (words.Length > 0)
                        runs.Add(new Run(RunKind.Words, words, part, look, Maps: false) { Marking = Marking.Deleted, Tip = Changed(change) });
                }
            }
            else if (name == Text.Note)
            {
                Noted(part, element, look, runs);
            }
            else if (name == Office.Annotation)
            {
                Commented(part, element, look, runs);
            }
            else if (name == Text.Ruby)
            {
                Rubied(part, element, look, runs);
            }
            else if (OdtNames.Shaped(name))
            {
                Framed(part, element, look, runs, anchored, width);
            }
            else if (name == Text.Placeholder)
            {
                // A prompt for what is to be written there, which prints as nothing: its room kept, nothing drawn in it.
                runs.Add(Unprinted(part, OdtWords.Characters(element), look));
            }
            else if (name == Field.Fieldmark)
            {
                if (Fieldmarked(element) is { } shown) runs.Add(new Run(RunKind.Words, shown, part, look, Maps: false) { Marking = marking, Link = link });
            }
            else if (name == Text.PageNumber || name == Text.PageCount)
            {
                // Measured as what it says where that is known yet — a header's page — else as what the document last wrote in it; set as
                // what it says on the page it lands on when that page is laid.
                var field = new PageField(name == Text.PageCount, element[Text.SelectPage] ?? "current", int.TryParse(element[Text.PageAdjust], out var by) ? by : 0);
                var said = _fields is { } fields ? field.Said(fields.Number, fields.Count) : OdtWords.Characters(element) is { Length: > 0 } written ? written : "1";

                _paged++;
                runs.Add(new Run(RunKind.Words, said, part, look, Maps: false) { Marking = marking, Link = link, Field = field });
            }
            else if (name == Text.SoftPageBreak || name == Text.Bookmark || name == Text.BookmarkStart || name == Text.BookmarkEnd
                     || name == Office.AnnotationEnd || name.Local.EndsWith("-mark", StringComparison.Ordinal)
                     || name.Local.EndsWith("-mark-start", StringComparison.Ordinal) || name.Local.EndsWith("-mark-end", StringComparison.Ordinal))
            {
                // Places named in the text, which draw nothing.
            }
            else if (name == Text.Hidden || (name == Text.ConditionalText && element[Text.IsHidden] == "true"))
            {
                // Text a condition hides.
            }
            else if (element[Text.IsHidden] != "true")
            {
                // A field, or anything else holding words: what it holds, as written there.
                Gather(part, look, marking, link, runs, anchored, width, behind);
            }
        }
    }

    /// <summary><paramref name="said"/> set in <paramref name="look"/> and drawn as nothing: a box as wide as it, standing in the line.</summary>
    private Run Unprinted(ContentPart part, string said, OdtRunLook look)
    {
        var (_, advance) = Measured(look).Of(said, 0, said.Length);
        var size = Size(look);

        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Box, part, stops: LayoutStops.None);
        into.Close();

        return new Run(RunKind.Inset, string.Empty, part, look, Maps: false)
        {
            Inset = into.Seal(),
            InsetWidth = (advance * look.Widen) + (look.LetterSpacing * K * said.Length),
            InsetHeight = size,
            InsetBaseline = size * 0.8,
        };
    }

    /// <summary>
    /// What a form field written as a mark shows, as LibreOffice shows it: a drop-down its chosen entry, else its first, else the five spaces of
    /// an empty field; a check box a box, crossed where it is checked. Null for any other — a text or date field shows what it holds.
    /// </summary>
    private static string? Fieldmarked(OdtElementNode mark)
    {
        var said = mark.Elements.Where(param => param.Is(Field.Param)).Select(param => (Name: param[Field.Name], Value: param[Field.Value] ?? string.Empty)).ToList();

        switch (mark[Field.Type])
        {
            case "vnd.oasis.opendocument.field.FORMDROPDOWN":
            {
                var entries = said.Where(param => param.Name == "Dropdown_ListEntry").Select(param => param.Value).ToList();
                var chosen = said.Find(param => param.Name == "Dropdown_Selected").Value is { } at && int.TryParse(at, out var index) && index >= 0 && index < entries.Count ? index : 0;
                return entries.Count > 0 ? entries[chosen] : EmptyField;
            }

            case "vnd.oasis.opendocument.field.FORMCHECKBOX":
                return said.Exists(param => param.Name == "Checkbox_Checked" && param.Value == "true") ? "☒" : "☐";

            default:
                return null;
        }
    }

    /// <summary>What LibreOffice shows for a form field holding nothing: five en spaces.</summary>
    private const string EmptyField = "     ";

    /// <summary>Words drawn as written: cased as their look says — small capitals cut into the capitals written and the ones made smaller.</summary>
    private static void Worded(ContentPart part, string text, OdtRunLook look, Marking marking, string? link, List<Run> runs)
    {
        if (look.Case != OdtCase.SmallCapitals)
        {
            var cased = Cased(text, look.Case);
            runs.Add(new Run(RunKind.Words, cased, part, look, Maps: cased.Length == text.Length) { Marking = marking, Link = link });
            return;
        }

        var small = look with { Size = look.Size * 0.8, Case = OdtCase.Upper };
        var at = 0;

        while (at < text.Length)
        {
            var lower = char.IsLower(text[at]);
            var end = at + 1;
            while (end < text.Length && char.IsLower(text[end]) == lower) end++;

            var cut = text[at..end].ToUpperInvariant();
            runs.Add(new Run(RunKind.Words, cut, new PartSlice(part, at, end - at), lower ? small : look with { Case = OdtCase.AsWritten },
                             Maps: cut.Length == end - at) { Marking = marking, Link = link });
            at = end;
        }
    }

    private static string Cased(string text, OdtCase casing) => casing switch
    {
        OdtCase.Upper => text.ToUpperInvariant(),
        OdtCase.Lower => text.ToLowerInvariant(),
        OdtCase.Capitalised => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text),
        _ => text,
    };

    private static string? Changed(OdtChange change) =>
        change.Author is null && change.Date is null ? null : string.Join(", ", new[] { change.Author, change.Date }.Where(said => said is not null));

    // ── Breaking ────────────────────────────────────────────────────────────

    /// <summary>
    /// The words of a face at a size as they measure, each measured once in a laying however often it is written — a document's words repeat, and
    /// every one of them is measured to break the lines and fill the pages.
    /// </summary>
    private sealed class WordMeasure(TextMeasure measure)
    {
        private readonly Dictionary<string, (double Width, double Advance)> _known = new(StringComparer.Ordinal);

        public (double Width, double Advance) Of(string text, int start, int length)
        {
            var word = start == 0 && length == text.Length ? text : text.Substring(start, length);
            if (_known.TryGetValue(word, out var known)) return known;

            return _known[word] = measure.Of(word);
        }
    }

    private readonly Dictionary<(LayoutFace Face, double Size), WordMeasure> _measures = [];

    /// <summary>How the words of <paramref name="run"/>'s face at its size measure, kept for the laying.</summary>
    private WordMeasure Measured(OdtRunLook run)
    {
        var key = (Face(run), Size(run));
        if (_measures.TryGetValue(key, out var known)) return known;

        return _measures[key] = new WordMeasure(Medium.Measuring(key.Item1, key.Item2));
    }

    /// <summary>
    /// <paramref name="runs"/> broken into lines of <paramref name="room"/>: a word at a time, a word wider than a whole line a letter at a time,
    /// a line ended where a break is written, the first line starting <paramref name="first"/> further in, and each line kept clear of the
    /// frames anchored in the paragraph.
    /// </summary>
    private List<Line> Break(List<Run> runs, OdtParagraphLook look, double room, double first, List<Anchored> anchored, double width, double left)
    {
        var lines = new List<Line>();
        var line = Open(0, first);
        var x = 0.0;

        for (var index = 0; index < runs.Count; index++)
        {
            var run = runs[index];

            switch (run.Kind)
            {
                case RunKind.Break:
                    line.Pieces.Add(new Piece(index, 0, 0));
                    line.Broken = true;
                    Close();
                    continue;

                case RunKind.Tab:
                {
                    var (stop, kind, dec, leader) = Stopped(look, line.Start + x, index, runs);

                    if (kind == OdtTabKind.Left && stop - line.Start > line.Room && x > 0)
                    {
                        Close();
                        (stop, kind, dec, leader) = Stopped(look, line.Start, index, runs);
                    }

                    line.Tabs.Add(new TabSet(line.Pieces.Count, stop, kind, dec, leader));
                    line.Pieces.Add(new Piece(index, 0, 0));
                    x = Math.Max(x, stop - line.Start);
                    continue;
                }

                case RunKind.Inset:
                    if (x > 0 && x + run.InsetWidth > line.Room) Close();
                    line.Pieces.Add(new Piece(index, 0, 0, line.Start + x));
                    x += run.InsetWidth;
                    continue;
            }

            var measure = Measured(run.Look);
            var text = run.Text;
            var spacing = run.Look.LetterSpacing * K;
            var at = 0;

            while (at < text.Length)
            {
                var end = at;
                while (end < text.Length && !char.IsWhiteSpace(text[end])) end++;
                if (end == at) end++;
                while (end < text.Length && char.IsWhiteSpace(text[end])) end++;

                var (inked, advance) = measure.Of(text, at, end - at);
                inked *= run.Look.Widen;
                advance = (advance * run.Look.Widen) + (spacing * (end - at));

                // A word that does not fit breaks where it may — at a hyphen it holds, or a place its language's patterns hyphenate it — as far
                // along as fits with the hyphen drawn after it; the rest goes on the next line.
                // Where it cannot break on this line, it goes to the next, and breaks there if it is still too wide for a line of its own.
                if (x + inked > line.Room)
                {
                    var split = Hyphenated(run, text, at, end, line.Room - x, measure, spacing, look.HyphenLadder, lines);
                    if (split is null && x > 0)
                    {
                        Close();
                        if (inked > line.Room) split = Hyphenated(run, text, at, end, line.Room, measure, spacing, look.HyphenLadder, lines);
                    }

                    if (split is { } broken)
                    {
                        line.Pieces.Add(new Piece(index, at, broken.Place, line.Start + x));
                        x += (measure.Of(text, at, broken.Place - at).Advance * run.Look.Widen) + (spacing * (broken.Place - at)) + broken.Hyphen;
                        line.Hyphen = broken.Hyphen > 0 ? run.Look : null;
                        Close();
                        at = broken.Place;
                        continue;
                    }
                }

                // A word wider than the whole line goes on a letter at a time.
                if (x == 0 && inked > line.Room && end - at > 1)
                {
                    var fits = at + 1;
                    while (fits < end && measure.Of(text, at, fits + 1 - at).Width <= line.Room) fits++;

                    line.Pieces.Add(new Piece(index, at, fits, line.Start + x));
                    x += measure.Of(text, at, fits - at).Advance;
                    Close();
                    at = fits;
                    continue;
                }

                line.Pieces.Add(new Piece(index, at, end, line.Start + x));
                x += advance;
                at = end;
            }
        }

        if (line.Pieces.Count > 0 || lines.Count == 0) Close();

        return lines;

        Line Open(double top, double hang)
        {
            var (start, roomHere, below) = Clear(anchored, top, width, left, room);

            return new Line { Start = Math.Max(hang + start, -left), Room = Math.Max(roomHere - hang, K), Top = below };
        }

        void Close()
        {
            line.Width = x;
            lines.Add(line);

            var top = line.Top + Estimate(line, runs);
            line = Open(top, 0);
            x = 0;
        }
    }

    /// <summary>
    /// Where the word <paramref name="text"/> holds from <paramref name="at"/> to <paramref name="end"/> breaks to fit <paramref name="room"/>, and
    /// how wide the hyphen drawn after the break is — or null where it cannot. It breaks after a hyphen written in it, at a soft hyphen, or where
    /// its language's patterns hyphenate it when its look says it may be — each as far along as fits — but not once the lines before it, as many
    /// as the paragraph's ladder allows, all ended hyphenated, nor for a word in capitals or shorter than the document hyphenates where it says so.
    /// </summary>
    private (int Place, double Hyphen)? Hyphenated(Run run, string text, int at, int end, double room, WordMeasure measure, double spacing, int? ladder, List<Line> lines)
    {
        const char Soft = '­';

        // The word itself: past what leads it, short of the spaces and marks after it.
        var first = at;
        while (first < end && !char.IsLetterOrDigit(text[first])) first++;
        var last = end;
        while (last > first && !char.IsLetterOrDigit(text[last - 1])) last--;
        if (last - first < 2) return null;

        if (ladder is { } most && lines.Count >= most && lines.Skip(lines.Count - most).All(each => each.Hyphen is not null)) return null;

        var hyphen = measure.Of("-", 0, 1).Width * run.Look.Widen;
        var places = new List<(int Place, double Hyphen)>();

        for (var letter = first + 1; letter < last; letter++)
        {
            if (text[letter - 1] == Soft) places.Add((letter, hyphen));
            else if (text[letter - 1] is '-' or '‐') places.Add((letter, 0));
        }

        var word = text.AsSpan(first, last - first);
        if (run.Look.Hyphenates && !word.Contains(Soft) && !word.ContainsAny('-', '‐')
            && (run.Look.HyphenShortest is not { } shortest || word.Length >= shortest)
            && !(run.Look.HyphenNoCaps && !word.ContainsAnyExcept(Capitals))
            && Hyphenator.For(run.Look.Language, run.Look.Country) is { } hyphenator)
        {
            foreach (var place in hyphenator.Points(word, run.Look.HyphenLeft, run.Look.HyphenRight)) places.Add((first + place, hyphen));
        }

        // The furthest along that fits with its hyphen, found by halving: a word only grows wider along it, so a few measures find it, however
        // many places it may break.
        places.Sort(static (a, b) => a.Place.CompareTo(b.Place));
        var (low, high, found) = (0, places.Count - 1, -1);

        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            var (place, drawn) = places[middle];

            if ((measure.Of(text, at, place - at).Width * run.Look.Widen) + (spacing * (place - at)) + drawn <= room)
            {
                found = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found < 0 ? null : places[found];
    }

    /// <summary>The letters that make a word written in capitals alone.</summary>
    private static readonly System.Buffers.SearchValues<char> Capitals = System.Buffers.SearchValues.Create("ABCDEFGHIJKLMNOPQRSTUVWXYZÀÁÂÃÄÅÆÇÈÉÊËÌÍÎÏÐÑÒÓÔÕÖØÙÚÛÜÝÞŒŸ'’");

    /// <summary>
    /// Where a line starting <paramref name="top"/> down the paragraph may stand among the frames anchored in it: how far in it starts, how much
    /// room it has, and how far down it goes — below a frame that lets no text beside it.
    /// </summary>
    private (double Start, double Room, double Top) Clear(List<Anchored> anchored, double top, double width, double left, double room)
    {
        var start = 0.0;
        var end = room;

        foreach (var (drift, wrap) in anchored)
        {
            if (wrap == "run-through" || drift.OnPage) continue;

            var (fromY, toY) = (drift.Y, drift.Y + drift.Height);
            if (top + 1 < fromY || top >= toY) continue;

            var fromX = drift.X - left;
            var toX = fromX + drift.Width;

            if (wrap == "none")
            {
                top = toY;
                continue;
            }

            // Text runs on the side with the more room, or the side the wrap names.
            var onLeft = wrap == "left" || (wrap is "dynamic" or "biggest" or "parallel" && fromX > room - toX);
            var gap = onLeft && wrap != "right" ? fromX - start : end - toX;

            // A side too narrow to set words in takes none, as a word processor leaves it: the line goes on below the frame. A dynamic wrap
            // wants room for a few words; any other, room for one.
            if (gap < (wrap == "dynamic" ? NarrowestDynamicSide : NarrowestSide) * K)
            {
                top = toY;
                continue;
            }

            if (wrap == "left" || (onLeft && wrap != "right")) end = Math.Min(end, fromX);
            else start = Math.Max(start, toX);
        }

        return (start, Math.Max(end - start, K), top);
    }

    /// <summary>The narrowest side of a dynamically wrapped frame words are set beside, in points: two centimetres, as Writer's.</summary>
    private const double NarrowestDynamicSide = 2 / 2.54 * 72;

    /// <summary>The narrowest side of a frame any other wrap sets words beside, in points: three hundred twips, as Writer's.</summary>
    private const double NarrowestSide = 300 / 20.0;

    /// <summary>About how tall a line comes to, before it is set: its tallest run's letters, by its paragraph's line height.</summary>
    private double Estimate(Line line, List<Run> runs)
    {
        var tallest = 0.0;

        foreach (var piece in line.Pieces)
        {
            var run = runs[piece.Run];
            tallest = Math.Max(tallest, run.Kind == RunKind.Inset ? run.InsetHeight : Size(run.Look) * 1.2);
        }

        return tallest;
    }

    /// <summary>The stop a tab at <paramref name="at"/> reaches: the paragraph's next stop past it, or the next of its evenly spaced ones.</summary>
    private (double Stop, OdtTabKind Kind, char Decimal, string? Leader) Stopped(OdtParagraphLook look, double at, int index, List<Run> runs)
    {
        var k = K;

        // A list's label followed by a tab reaches the list's own stop where the label ends short of it.
        if (runs[index].Stop is { } own && own > at + 0.5) return (own, OdtTabKind.Left, '.', null);

        foreach (var stop in look.Stops)
            if (stop.Position * k > at + 0.5) return (stop.Position * k, stop.Kind, stop.DecimalCharacter, stop.Leader);

        var every = Math.Max(look.EveryStop, 1) * k;
        return ((Math.Floor((at + 0.5) / every) + 1) * every, OdtTabKind.Left, '.', null);
    }
}
