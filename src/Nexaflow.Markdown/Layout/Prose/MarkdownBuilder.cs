using System.Globalization;
using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.PlainText;
using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Layout.Prose;

/// <summary>
/// A markdown document, on the renderer-free layout tree — the WPF builder's layout, made through a medium.
///
/// <para>
/// A pilot of the builder living beside its parser: it reads the same reading, makes the same tree and asks the same questions
/// of it, with every resource it draws with asked of an <see cref="ILayoutMedium"/>. What it does not do is what the WPF builder
/// does only when a document is laid <em>again</em> — set down a block that reads as it did — since that is a graft of the
/// layout already made, the same either way.
/// </para>
/// </summary>
public sealed partial class MarkdownBuilder : ContentBuilder
{
    private const double Widest = 640;
    private const double Biggest = 600;

    private double _y;
    private double _reach;

    /// <summary>The first and the last of the document's own blocks laid.</summary>
    private (ContentPart? First, ContentPart? Last) _ends;

    /// <summary>How far along each box the block being laid slid sideways was slid as it was laid, kept with the block (<see cref="KeptLaying.Slides"/>).</summary>
    private List<(object Reader, double At)>? _slides;

    public MarkdownBuilder(ContentReading reading, EditState state, LayoutStyle style, bool isReadOnly, ILayoutMedium medium,
                                   LayoutHost host)
        : base(reading, state, style, isReadOnly, medium, host)
    {
    }

    /// <summary>Unreadable source shown in a monospaced face, so it reads as the source it is.</summary>
    protected override LayoutCharacters Characters
    {
        get
        {
            var face = Face.Plain with { Mono = true };
            return new LayoutCharacters(Typeface(face), Size(face), Style.Text);
        }
    }

    protected override Laid? Build()
    {
        if (Reading.Root.Length == 0 || Reading.Root.Children.All(child => child.Role == Roles.Trivia || child.Derived)) return null;

        var into = new LayoutBuilder(Medium, Expected());

        into.Open(LayoutPieces.Document, Reading.Root, stops: LayoutStops.None);
        Blocks(into, Reading.Root, 0, Fits(Room));
        into.Close();

        return new Laid(into.Seal(), Math.Max(_reach, 1), Math.Max(_y, 1), Trouble()) { Ends = _ends };
    }

    /// <summary>
    /// About how many pieces the document will come to: what its kept blocks came to last time, and a little over for the block typed
    /// in — so the document's lists are made once at about the size they end up rather than grown to it.
    /// </summary>
    private int Expected()
    {
        if (LaidBlocks.Of(Reading.Root) is not { } laid) return 0;

        var pieces = 1;
        for (var at = 0; at < Reading.Root.Children.Count; at++)
            if (!Reading.Root.Children[at].Derived && laid.For(at)?.Last is { } last) pieces += last.Tree.Count;

        return pieces + (pieces / 8);
    }

    // ── Blocks ──────────────────────────────────────────────────────────────

    private void Blocks(LayoutBuilder into, ContentPart holder, double x, double room)
    {
        ContentPart? above = null;

        var whole = holder.Parent is null;
        var laid = whole ? LaidBlocks.Of(holder) : null;

        for (var at = 0; at < holder.Children.Count; at++)
        {
            var part = holder.Children[at];
            if (part.Derived || part.Role == Roles.Trivia || part.Kind is MarkdownKinds.Task or MarkdownKinds.Marker) continue;
            if (part.Kind is MarkdownKinds.FrontMatter or MarkdownKinds.Reference) continue;

            // What the reader folded away of the document: nothing a folded section holds is laid, and its heading says how much waits.
            var fold = whole ? FoldOf(part) : default;
            if (fold.Hidden) continue;

            if (above is not null) _y += Between(above, part);
            above = part;

            if (whole)
            {
                Whole(into, part, x, room, laid?.For(at));
                _ends = (_ends.First ?? part, part);
            }
            else Block(into, part, x, room);

            if (fold.Folded is { } key) Fold(into, part, key, fold.Behind, x);
        }
    }

    private void Fold(LayoutBuilder into, ContentPart heading, string key, int blocks, double x)
    {
        var says = Glyphs($"+{blocks}", Face.Plain with { Scale = 0.85, Ink = Style.TextMuted });
        var pad = Style.TextSize * 0.4;

        _y += Gap * 0.3;

        var box = Medium.Rectangle(new LayoutRect(0, 0, says.Width + (pad * 2), says.Height + (pad * 0.5)), 3, 3);

        into.Open(LayoutPieces.Fold, heading, new LayoutPoint(x, _y), LayoutStops.None);
        into.Acts(new LayoutActions { Click = new LayoutAsk(LayoutVerbs.Expand, key, "Unfold this section") });
        into.Draw(new GeometryMark(box, Style.QuoteBg, null));
        into.Occupies(box);
        into.Draw(new TextMark(says, new LayoutPoint(pad, pad * 0.25), Style.TextMuted));
        into.Close();

        _y += box.Bounds.Height;
        Reached(x + box.Bounds.Width);
    }

    private double Between(ContentPart above, ContentPart below) => MarkdownGaps.Between(above, below, Style);

    /// <summary>One block of the document, as a piece of its own standing at the top of its own frame, its picture kept once painted.</summary>
    /// <summary>
    /// One block of the document, as a piece of its own standing at the top of its own frame — so it means the same wherever it is set
    /// down, and its picture is kept once painted.
    ///
    /// <para>
    /// Where the reading says the block reads exactly as it did last time (<see cref="LaidBlocks"/>), the layout it was given then is
    /// set down again rather than laid again: the same block at the same room lays out the same. Only what its pieces stand for has
    /// moved, and by one amount. Not where somebody is being shown the characters of it, which is a different drawing of the same
    /// block, and not where a part of it cannot be found again, which is laid afresh rather than guessed at. What is kept is always of
    /// this reading, so a layout never holds a reading older than the one it was set down from.
    /// </para>
    /// </summary>
    private void Whole(LayoutBuilder into, ContentPart part, double x, double room, LaidBlock? laid)
    {
        var shown = State.Raw is { } zone && zone.Start <= part.End && part.Start <= zone.End;

        if (!shown && laid?.Last is { } last && last.Room == room && last.IsReadOnly == IsReadOnly && last.SlidAsLaid(Slid) && last.TroubleAt(part) is { } trouble)
        {
        // The tree it was laid as, put down as it is — each part it names found in the block as it reads now only when asked after — so a block
        // kept costs one piece, and keeps the places, the index and the picture worked out for it with it.
        into.Open(LayoutPieces.Whole, at: new LayoutPoint(0, _y), stops: LayoutStops.None, paints: last.Painted);
        into.Mount(new LayoutMount(last.Tree, last.Part, part));
        into.Close();
        _borrowed.AddRange(trouble);

            _y += last.Height;
            Reached(last.Reach);
            return;
        }

        var (y, reach, borrowed) = (_y, _reach, _borrowed.Count);
        (_y, _reach) = (0, 0);

        var apart = Rent();
        var slides = _slides;
        _slides = [];

        apart.Open(LayoutPieces.Whole, stops: LayoutStops.None);
        Block(apart, part, x, room);

        // A block keeps the picture it was painted as, unless it puts trees down — a fence's lines, a body's units — which keep their own,
        // so only those of them near the screen are painted, however much the block holds. The picture is kept by the block's own piece,
        // which holds what it was laid as, so a laying that keeps the block keeps the picture with it.
        var painted = apart.PutsDown ? null : new LayoutPaint(Kept: new LayoutKept());
        apart.Close();

        var made = Sealed(apart);
        var slid = _slides;
        _slides = slides;
        var (height, reached) = (_y, _reach);
        (_y, _reach) = (y, Math.Max(reach, reached));

        // The block's own piece, holding what it was laid as put down whole — so the next laying that keeps it puts down this very tree.
        into.Open(LayoutPieces.Whole, at: new LayoutPoint(0, _y), stops: LayoutStops.None, paints: painted);
        into.Mount(new LayoutMount(made));
        into.Close();
        _y += height;

        if (laid is not null)
            laid.Last = shown ? null : new KeptLaying(part, made, height, reached, [.. _borrowed.Skip(borrowed)], room, IsReadOnly, slid, Painted: painted);
    }

    private void Block(LayoutBuilder into, ContentPart part, double x, double room)
    {
        switch (part.Kind)
        {
            case MarkdownKinds.Written: Sourced(into, part, x, room); return;
            case MarkdownKinds.Heading: Heading(into, part, x, room); return;
            case MarkdownKinds.Rule: Rule(into, part, x, room); return;
            case MarkdownKinds.Page: Paged(into, part, x, room); return;
            case MarkdownKinds.Quote:
            case MarkdownKinds.Alert: Quoted(into, part, x, room); return;
            case MarkdownKinds.List: Listed(into, part, x, room); return;
            case MarkdownKinds.Item: Item(into, part, x, room, null); return;
            case MarkdownKinds.Table: Tabled(into, part, x, room); return;
            case Kinds.Block:
            case MarkdownKinds.Code: Fenced(into, part, x, room); return;

            case MarkdownKinds.Definition: Blocks(into, Body(part), x, room); return;
            case MarkdownKinds.Term: Text(into, Body(part), x, room, Face.Plain with { Bold = true, Ink = Style.DefTerm }); return;
            case MarkdownKinds.Described: Described(into, part, x, room); return;
            case MarkdownKinds.Figure: Figured(into, part, x, room); return;
            case MarkdownKinds.Caption: Captioned(into, part, x, room); return;
            case MarkdownKinds.Footer: Footed(into, part, x, room); return;

            case MarkdownKinds.Html: Muted(into, part, x, room); return;

            case MarkdownKinds.Reference: AsWritten(into, part, x, room); return;

            default:
                if (part.Node.HeldAs(MarkdownRoles.Typeset) is ParagraphLook look) Paragraph(into, part, x, room, look);
                else Text(into, Body(part), x, room, Face.Plain);

                return;
        }
    }

    private void Paragraph(LayoutBuilder into, ContentPart part, double x, double room, ParagraphLook look)
    {
        var em = Style.TextSize;
        var start = Math.Max(look.Indent * em, 0);
        var width = room - start - Math.Max(look.EndIndent * em, 0);

        Text(into, Body(part), x + start, Math.Max(width, em), Face.Plain, look);
    }

    private void Sourced(LayoutBuilder into, ContentPart part, double x, double room) =>
        Set(into, part.Part(Roles.Body) is { } body ? (body, body.Text) : null, part, Face.Plain with { Mono = true, Scale = 0.96 }, x, room,
            LayoutText.SourceKind, Style.Text);

    private double Set(LayoutBuilder into, (ISourcePart Part, string Says)? written, ContentPart holder, Face face, double x, double room,
                       string kind, LayoutInk ink)
    {
        var says = written?.Says ?? string.Empty;
        var glyphs = Glyphs(says.Length == 0 ? " " : says, face);
        glyphs.Bound(Math.Max(1, room), LayoutAlign.Left);

        LayoutText.Words(into, glyphs, new LayoutPoint(x, _y), Math.Max(1, room), LayoutAlign.Left, written?.Part ?? holder, kind,
                           maps: says.Length > 0, ink: ink);

        _y += glyphs.Height;
        Reached(x + room);
        return glyphs.Height;
    }

    private static List<(ISourcePart Part, string Says)> Held(ContentPart part)
    {
        if (part.Part(Roles.Body) is not { } body) return [];

        if (body.Children.Count == 0) return [Shown(body, body.Kind == Kinds.Nested ? ContentNested.Own(body.Node) : body.Text)];

        var runs = new List<(ISourcePart Part, string Says)>();

        foreach (var child in body.Children)
            if (child.Role != Roles.Trivia && !child.Derived) runs.Add(Shown(child, child.Text.TrimEnd('\r', '\n')));

        return runs;

        static (ISourcePart, string) Shown(ContentPart held, string text) => (text.Length == held.Length ? held : new PartSlice(held, 0, text.Length), text);
    }

    private static readonly double[] Ranks = [1.9, 1.55, 1.3, 1.15, 1.0, 0.92];

    private void Heading(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var rank = Rank(part);

        _y += Gap * 0.4;
        Text(into, Body(part), x, room, Face.Plain with
        {
            Bold = true,
            Scale = Ranks[Math.Clamp(rank, 1, Ranks.Length) - 1],
            Ink = Style.Heading,
        });

        if (rank > 2) return;

        var thick = Math.Max(1, Style.TextSize / 16);

        _y += Gap * 0.25;

        into.Open(LayoutPieces.Rule, part, new LayoutPoint(x, _y), LayoutStops.None);
        into.Draw(new RuleMark(new LayoutRect(0, 0, Math.Max(room, 1), thick), Style.Hr));
        into.Close();

        _y += thick;
    }

    private static int Rank(ContentPart part) =>
        int.TryParse(part.Node.Said(MarkdownRoles.Rank), CultureInfo.InvariantCulture, out var rank) ? Math.Clamp(rank, 1, 6) : 1;

    private void Rule(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var thick = Math.Max(1, Style.TextSize / 13.5);

        into.Open(LayoutPieces.Rule, part, new LayoutPoint(x, _y), LayoutStops.None);
        into.Draw(new RuleMark(new LayoutRect(0, Gap * 0.5, Math.Max(room, 1), thick), Style.Hr));
        into.Covers(new LayoutRect(0, 0, Math.Max(room, 1), thick + Gap));
        into.Close();

        _y += thick + Gap;
        Reached(x + room);
    }

    private const int PageLines = 3;

    private void Paged(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var height = PageLines * Space.Height;

        into.Open(LayoutPieces.Page, part, new LayoutPoint(x, _y), LayoutStops.None);
        into.Covers(new LayoutRect(0, 0, Math.Max(room, 1), height));
        into.Close();

        _y += height;
        Reached(x + room);
    }

    private void Quoted(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var bar = Math.Max(2, Style.TextSize * 4 / 13.5);
        var pad = Style.TextSize * 0.6;
        var inside = Math.Max(room - bar - pad * 2, 1);

        var (ink, label) = Calls(part);

        var (tree, _, height0) = Apart(sub =>
        {
            if (label is not null) Labelled(sub, part, label, ink, inside);

            Blocks(sub, Body(part), 0, inside);
        });

        var height = height0 + pad;
        var top = _y;

        into.Open(LayoutPieces.Block, part, new LayoutPoint(x, top), LayoutStops.None);
        into.Draw(new WashMark(new LayoutRect(0, 0, Math.Max(room, 1), height), Style.QuoteBg));
        into.Draw(new RuleMark(new LayoutRect(0, 0, bar, height), ink));
        into.Graft(tree, new LayoutPoint(bar + pad, pad * 0.5));
        into.Close();

        _y = top + height;
        Reached(x + room);
    }

    private (LayoutInk Ink, string? Label) Calls(ContentPart part)
    {
        if (part.Kind != MarkdownKinds.Alert) return (Style.Accent, null);

        var name = Marker(part)?.Part(Roles.Name)?.Text ?? string.Empty;

        return name.ToUpperInvariant() switch
        {
            "NOTE" => (Style.Accent, "Note"),
            "TIP" => (Style.Success, "Tip"),
            "IMPORTANT" => (Style.Important, "Important"),
            "WARNING" => (Style.Warning, "Warning"),
            "CAUTION" => (Style.Danger, "Caution"),
            "" => (Style.Accent, null),
            _ => (Style.Accent, char.ToUpperInvariant(name[0]) + name[1..].ToLowerInvariant()),
        };
    }

    private void Labelled(LayoutBuilder into, ContentPart part, string label, LayoutInk ink, double room)
    {
        var glyphs = Glyphs(label, Face.Plain with { Bold = true, Ink = ink });

        LayoutText.Words(into, glyphs, new LayoutPoint(0, _y), Math.Max(room, 1), LayoutAlign.Left,
                           Marker(part) ?? (ISourcePart)part, LayoutPieces.Words, maps: false, ink: ink);

        _y += glyphs.Height;
    }

    private static ContentPart? Marker(ContentPart alert) =>
        Body(alert).Children.FirstOrDefault(child => child.Kind == MarkdownKinds.Marker);

    // ── Lists ───────────────────────────────────────────────────────────────

    private void Listed(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var counting = Counted(part);
        var number = counting?.Start ?? 0;
        var first = true;

        foreach (var item in Body(part).Children)
        {
            if (item.Kind != MarkdownKinds.Item) continue;

            if (!first) _y += Gap * 0.35;
            first = false;

            Item(into, item, x, room, counting is null ? null : new MarkdownNumbering(counting.Bullet, number++));
        }
    }

    private static MarkdownNumbering? Counted(ContentPart part) =>
        Body(part).Children
            .Select(child => child.Node.Held as MarkdownNumbering)
            .FirstOrDefault(counting => counting is not null);

    private void Item(LayoutBuilder into, ContentPart item, double x, double room, MarkdownNumbering? counting)
    {
        var indent = Style.TextSize * 1.6;
        var tick = item.Children.FirstOrDefault(child => child.Kind == MarkdownKinds.Task);

        if (tick is not null) Ticked(into, tick, x + indent * 0.2);
        else Marker(into, item, x, indent, counting);

        Blocks(into, item, x + indent, Math.Max(room - indent, 1));
    }

    private void Marker(LayoutBuilder into, ContentPart item, double x, double indent, MarkdownNumbering? counting)
    {
        var written = item.Children.FirstOrDefault(child => child.Role == Roles.Trivia && !child.Derived);
        var face = Face.Plain with { Ink = Style.TextMuted };
        var glyphs = Glyphs(Numbered(counting), face);

        LayoutText.Words(into, glyphs, new LayoutPoint(x, _y), indent * 0.85, LayoutAlign.Left, written ?? item, LayoutPieces.Marker,
                           maps: false, writes: written is not null, ink: face.Ink);
    }

    private static string Numbered(MarkdownNumbering? counting)
    {
        if (counting is not { Start: > 0 } at) return "•";

        return at.Bullet switch
        {
            'a' => $"{Lettered(at.Start)}.",
            'A' => $"{Lettered(at.Start).ToUpperInvariant()}.",
            'i' => $"{Roman(at.Start).ToLowerInvariant()}.",
            'I' => $"{Roman(at.Start)}.",
            _ => $"{at.Start}.",
        };
    }

    private static string Lettered(int number)
    {
        var said = string.Empty;

        for (var left = number; left > 0; left = (left - 1) / 26)
            said = (char)('a' + ((left - 1) % 26)) + said;

        return said;
    }

    private static readonly (int Worth, string Sign)[] Numerals =
    [
        (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"),
        (100, "C"), (90, "XC"), (50, "L"), (40, "XL"),
        (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I"),
    ];

    private static string Roman(int number)
    {
        if (number < 1 || number > 3999) return number.ToString(CultureInfo.InvariantCulture);

        var said = new StringBuilder();
        var left = number;

        foreach (var (worth, sign) in Numerals)
            while (left >= worth)
            {
                said.Append(sign);
                left -= worth;
            }

        return said.ToString();
    }

    private void Ticked(LayoutBuilder into, ContentPart tick, double x)
    {
        var done = tick.Part(MarkdownRoles.Done) is not null;
        var side = Style.TextSize * 0.82;
        var round = side * 0.22;

        into.Open(LayoutPieces.Tick, tick, new LayoutPoint(x, _y + Style.TextSize * 0.22));
        into.Draw(new GeometryMark(Medium.Rectangle(new LayoutRect(0, 0, side, side), round, round),
                                           done ? Style.Accent : null, Medium.Stroke(Style.CodeBorder, Math.Max(1, side * 0.09))));

        if (done) into.Draw(new GeometryMark(Ticking(side), null, Medium.Stroke(Style.Text, Math.Max(1.4, side * 0.14))));

        into.Acts(new LayoutActions
        {
            Click = new LayoutAsk(LayoutPieces.TickVerb, done ? "off" : "on",
                                       done ? Style.Says("Text.Markdown.TaskUndone") : Style.Says("Text.Markdown.TaskDone")),
        });

        into.Covers(new LayoutRect(0, 0, side, side));
        into.Close();

        Reached(x + side);
    }

    private LayoutShape Ticking(double side)
    {
        var path = Medium.Outline(evenOdd: true);
        path.Begin(new LayoutPoint(side * 0.22, side * 0.52), filled: true, closed: false);
        path.LineTo(new LayoutPoint(side * 0.42, side * 0.73));
        path.LineTo(new LayoutPoint(side * 0.79, side * 0.27));

        return path.Close();
    }

    // ── What another language, or nobody, reads ─────────────────────────────

    private void Fenced(LayoutBuilder into, ContentPart part, double x, double room)
    {
        // Text and code are set as what the page shows as written is: in the same box, laid in the room inside it. The document's own code — a
        // fence naming no language, code indented — is plain text, laid as a fence of text is, so every fence sets its lines alike.
        var writtenIn = part.Kind == MarkdownKinds.Code ? TextParser.Language : null;
        var pad = writtenIn is not null || BoxedAsWritten(part) ? WrittenPad : 0;
        var inside = Math.Max(1, room - pad * 2);
        var nested = Nested(part, inside, LayoutStanding.Block, writtenIn);

        if (nested is { Draws: true, Laid.ShowsSource: false } inset)
        {
            _borrowed.AddRange(inset.Laid.Trouble);

            // Lines kept whole that are wider than the box slide sideways inside it where the host can slide them; where it cannot, the
            // box widens with them.
            var slide = pad > 0 && inset.Width > inside + SlideSlack && SlideOf(part) is { } reader ? Sliding(reader, inside, inset, pad) : null;
            var wide = pad == 0 ? inset.Width : slide is null ? Math.Max(room, inset.Width + pad * 2) : room;
            var tall = inset.Height + pad * 2 + (slide is null ? 0 : SlideBarRoom);

            into.Open(LayoutPieces.Block, part, new LayoutPoint(x, _y), stops: LayoutStops.None);
            if (slide is not null) into.Acts(new LayoutActions { Slide = slide });
            if (pad > 0) into.Draw(new WashMark(new LayoutRect(0, 0, Math.Max(wide, 1), tall), Style.CodeBg));

            if (slide is null) inset.Set(into, new LayoutPoint(pad, pad), LayoutPieces.Block);
            else SlidIn(into, inset, slide);

            into.Close();

            _y += tall;
            Reached(x + wide);

            return;
        }

        if (nested is { Laid.Trouble.Count: > 0 } unread) Unreadable(into, part, x, room, unread.Laid.Trouble);
        else AsWritten(into, part, x, room);
    }

    /// <summary>How much wider than its box a fence's lines have to be before the box slides, so rounding never puts a bar under it.</summary>
    private const double SlideSlack = 0.5;

    /// <summary>How thick the bar under a box that slides is.</summary>
    private const double SlideBarThickness = 5;

    /// <summary>How much taller a box that slides is, for its bar and the space round it.</summary>
    private const double SlideBarRoom = SlideBarThickness + 4;

    /// <summary>The fewest the part of that bar standing for what shows is across, so there is always something to take hold of.</summary>
    private const double SlideThumbLeast = 24;

    /// <summary>
    /// How a box <paramref name="shown"/> across, its lines set <paramref name="pad"/> in from its edges, shows <paramref name="inset"/>, which the
    /// host knows by <paramref name="reader"/>: slid as far along as the reader slid it and never past the end of it, with where what shows, the
    /// bar under it and the part of the bar standing for what shows all stand. What the host said is kept with the block being laid, so the
    /// block is laid again when the reader slides it.
    /// </summary>
    private LayoutSlide Sliding(object reader, double shown, LayoutInset inset, double pad)
    {
        var said = Slid(reader);
        _slides?.Add((reader, said));

        var furthest = Math.Max(0, inset.Width - shown);
        var at = Math.Clamp(said, 0, furthest);

        var thumb = Math.Min(shown, Math.Max(SlideThumbLeast, shown * shown / inset.Width));
        var bar = new LayoutRect(pad, pad + inset.Height + (SlideBarRoom - SlideBarThickness) / 2, shown, SlideBarThickness);

        return new LayoutSlide(shown, inset.Width, at, reader)
        {
            Window = new LayoutRect(pad, pad, shown, inset.Height),
            Bar = bar,
            Thumb = new LayoutRect(bar.X + (furthest <= 0 ? 0 : (shown - thumb) * at / furthest), bar.Y, thumb, SlideBarThickness),
        };
    }

    /// <summary>
    /// <paramref name="inset"/> set in its box where <paramref name="slide"/> says what of it shows, as much as shows of it across cut out of it,
    /// and under it the bar saying how much that is and where along it.
    /// </summary>
    private void SlidIn(LayoutBuilder into, LayoutInset inset, LayoutSlide slide)
    {
        var window = slide.Window;

        into.Open(LayoutPieces.Slid, at: new LayoutPoint(window.X, window.Y), stops: LayoutStops.None,
                  paints: new LayoutPaint(Clip: Medium.Rectangle(new LayoutRect(0, 0, window.Width, window.Height))));
        inset.Set(into, new LayoutPoint(-slide.At, 0), LayoutPieces.Block);
        into.Close();

        into.Open(LayoutPieces.SlideBar, at: new LayoutPoint(slide.Bar.X, slide.Bar.Y), stops: LayoutStops.None);
        into.Draw(new RuleMark(new LayoutRect(0, 0, slide.Bar.Width, slide.Bar.Height), Style.CodeBorder));

        into.Open(LayoutPieces.SlideThumb, at: new LayoutPoint(slide.Thumb.X - slide.Bar.X, 0), stops: LayoutStops.None);
        into.Draw(new RuleMark(new LayoutRect(0, 0, slide.Thumb.Width, slide.Thumb.Height), Style.TextMuted));
        into.Close();

        into.Close();
    }

    /// <summary>How far in from every side of its box what is shown as written is set.</summary>
    private double WrittenPad => Style.TextSize * 0.55;

    private void AsWritten(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var held = Held(part);
        var pad = WrittenPad;
        var face = Face.Plain with { Mono = true, Scale = 0.94 };

        var glyphs = new IShapedText[held.Count];
        for (var at = 0; at < held.Count; at++)
        {
            glyphs[at] = Glyphs(held[at].Says.Length == 0 ? " " : held[at].Says, face);
            glyphs[at].Bound(Math.Max(1, room - pad * 2), LayoutAlign.Left);
        }

        var marks = held.Count == 0 ? Marks(part) : [];
        var line = Glyphs(" ", face).Height;
        var height = (held.Count > 0 ? glyphs.Sum(set => set.Height) : (marks.Count(Ends) + 1) * line) + pad * 2;
        var top = _y;

        into.Open(LayoutPieces.Block, part, new LayoutPoint(x, top), LayoutStops.None);
        into.Draw(new WashMark(new LayoutRect(0, 0, Math.Max(room, 1), height), Style.CodeBg));
        into.Close();

        var (across, down) = (x + pad, top + pad);

        for (var at = 0; at < held.Count; at++)
        {
            LayoutText.Words(into, glyphs[at], new LayoutPoint(across, down), Math.Max(1, room - pad * 2), LayoutAlign.Left,
                               held[at].Part, LayoutPieces.Verbatim, maps: held[at].Says.Length > 0, ink: Style.Text);
            down += glyphs[at].Height;
        }

        foreach (var mark in marks)
        {
            if (Ends(mark))
            {
                (across, down) = (x + pad, down + line);
                continue;
            }

            var set = Glyphs(mark.Text, face);
            LayoutText.Words(into, set, new LayoutPoint(across, down), set.Width + 1, LayoutAlign.Left, mark, LayoutPieces.Verbatim,
                               maps: true, ink: Style.Text);
            across += set.Width;
        }

        _y = top + height;
        Reached(x + room);

        static bool Ends(ContentPart mark) => mark.Text.Trim('\r', '\n').Length == 0;
    }

    private static List<ContentPart> Marks(ContentPart part) =>
        [.. part.SelfAndDescendants().Where(piece => piece.Children.Count == 0 && !piece.Derived && piece.Length > 0)];

    private void Unreadable(LayoutBuilder into, ContentPart part, double x, double room, IReadOnlyList<LayoutDiagnostic> why)
    {
        var block = ContentNested.Holders(part.Part(Roles.Body) ?? part).FirstOrDefault() ?? part;
        var face = Face.Plain with { Mono = true, Scale = 0.94 };
        var shown = SourceShown.Lay(block, why, Medium, Typeface(face), Size(face), face.Ink ?? Style.Text, Style, Fits(room));
        _borrowed.AddRange(shown.Trouble);

        into.Open(LayoutPieces.Block, part, new LayoutPoint(x, _y), stops: LayoutStops.None);
        into.Graft(shown.Tree, default);
        into.Close();
        _y += shown.Height;
        Reached(x + shown.Width);
    }

    private void Muted(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var face = Face.Plain with { Mono = true, Scale = 0.94, Ink = Style.TextMuted };
        var held = Held(part);

        if (held.Count == 0) Set(into, null, part, face, x, room, LayoutPieces.Verbatim, Style.TextMuted);

        foreach (var run in held) Set(into, run, part, face, x, room, LayoutPieces.Verbatim, Style.TextMuted);
    }

    private void Described(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var indent = Style.TextSize * 1.8;

        Blocks(into, Body(part), x + indent, Math.Max(room - indent, 1));
    }

    private void Figured(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var pad = Style.TextSize * 0.9;
        var inside = Math.Max(room - (pad * 2), 1);

        var (tree, _, laidHeight) = Apart(sub => Blocks(sub, Body(part), 0, inside));

        var height = laidHeight + (pad * 1.2);
        var round = Math.Max(2, Style.TextSize * 0.3);
        var top = _y;

        into.Open(LayoutPieces.Block, part, new LayoutPoint(x, top), LayoutStops.None);
        into.Draw(new GeometryMark(Medium.Rectangle(new LayoutRect(0, 0, Math.Max(room, 1), height), round, round),
                                           Style.FigureBg, Medium.Stroke(Style.FigureBorder, 1)));
        into.Graft(tree, new LayoutPoint(pad, pad * 0.6));
        into.Close();

        _y = top + height;
        Reached(x + room);
    }

    private void Captioned(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var face = Face.Plain with { Italic = true, Scale = Caption, Ink = Style.TextMuted };
        var (tree, width, height) = Apart(sub => Text(sub, Body(part), 0, room, face));

        into.Open(LayoutPieces.Block, part, new LayoutPoint(x + Math.Max((room - width) / 2, 0), _y), LayoutStops.None);
        into.Graft(tree, default);
        into.Close();

        _y += height;
        Reached(x + room);
    }

    private void Footed(LayoutBuilder into, ContentPart part, double x, double room)
    {
        var pad = Style.TextSize * 0.3;
        var thick = Math.Max(1, Style.TextSize / 13.5);

        var (tree, _, laidHeight) = Apart(sub => Blocks(sub, Body(part), 0, room));

        var height = thick + (pad * 2) + laidHeight;
        var top = _y;

        into.Open(LayoutPieces.Block, part, new LayoutPoint(x, top), LayoutStops.None);
        into.Draw(new RuleMark(new LayoutRect(0, 0, Math.Max(room, 1), thick), Style.Hr));
        into.Draw(new WashMark(new LayoutRect(0, thick, Math.Max(room, 1), height - thick), Style.FooterBg));
        into.Graft(tree, new LayoutPoint(0, thick + pad));
        into.Close();

        _y = top + height;
        Reached(x + room);
    }

    private static double Caption => 12.0 / 13.5;

    // ── Keeping count ───────────────────────────────────────────────────────

    private double Gap => MarkdownGaps.Usual(Style);

    private void Reached(double x) => _reach = Math.Max(_reach, x);

    private static double Fits(double room) => double.IsFinite(room) && room > 0 ? room : Widest;

    private (LayoutTree Tree, double Width, double Height) Apart(Action<LayoutBuilder> lay)
    {
        var (y, reach) = (_y, _reach);
        (_y, _reach) = (0, 0);

        var into = Rent();
        lay(into);

        var (width, height) = (Math.Max(_reach, 1), Math.Max(_y, 0));
        (_y, _reach) = (y, reach);

        return (Sealed(into), width, height);
    }

    private LayoutBuilder Rent() => _builders.Count > 0 ? _builders.Pop() : new LayoutBuilder(Medium);

    private LayoutTree Sealed(LayoutBuilder built)
    {
        var tree = built.Seal();

        built.Clear();
        _builders.Push(built);

        return tree;
    }

    private readonly Stack<LayoutBuilder> _builders = new();

    private static ContentPart Body(ContentPart part) => part.Part(Roles.Body) ?? part;

    private IReadOnlyList<LayoutDiagnostic> Trouble() =>
        [.. ContentNested.OwnParts(Reading.Root)
            .Where(part => part.Node.Trouble is not null)
            .Select(part => LayoutDiagnostic.Of(part, part.Node.Trouble!)),
         .. _borrowed];

    private readonly List<LayoutDiagnostic> _borrowed = [];
}
