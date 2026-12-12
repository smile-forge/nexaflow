using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

/// <summary>
/// One piece of a document's flow laid once — a line of a paragraph, a row of a table, a block set in columns — as a tree of its own, and
/// what the pages need to know to place it: how tall it is, the room above and below it, whether it may be parted from what follows, what
/// breaks before it, and the footnotes and frames that go where it goes.
/// </summary>
internal sealed class OdtSlice
{
    private readonly Func<LayoutTree> _lay;
    private LayoutTree? _tree;

    /// <summary>A slice laid already.</summary>
    public OdtSlice(LayoutTree tree, double height)
    {
        _tree = tree;
        _lay = () => tree;
        Height = height;
    }

    /// <summary>A slice whose tree is laid only once the page it lands on is laid: its height said from what was measured of it.</summary>
    public OdtSlice(Func<LayoutTree> lay, double height)
    {
        _lay = lay;
        Height = height;
    }

    /// <summary>Its tree, laid the first time something asks for it.</summary>
    public LayoutTree Tree => _tree ??= _lay();

    public double Height { get; }

    /// <summary>The stretch of source it is drawn from — what a page laid of it says it laid — or null for a slice drawn from none.</summary>
    public (int Start, int End)? Source { get; set; }

    /// <summary>How far in from the left of the room it is laid in it stands.</summary>
    public double X { get; set; }

    /// <summary>The room above it, left out at the top of a page or a column.</summary>
    public double Before { get; set; }

    /// <summary>The room below it.</summary>
    public double After { get; set; }

    /// <summary>Whether it must stand on the same page or column as the slice after it.</summary>
    public bool KeepWithNext { get; set; }

    public OdtBreak BreakBefore { get; set; }

    public OdtBreak BreakAfter { get; set; }

    /// <summary>The master page the page it starts is set on, where it starts one on a master page of its own.</summary>
    public string? Master { get; set; }

    /// <summary>The number the page it starts is numbered from, where it says.</summary>
    public int? PageNumber { get; set; }

    /// <summary>The footnotes its lines cite, laid at the width of a page's footnotes, each a slice of its own.</summary>
    public List<OdtSlice>? Notes { get; set; }

    /// <summary>The frames anchored to the page it lands on, placed on that page.</summary>
    public List<OdtFloat>? Floats { get; set; }

    /// <summary>A block set in columns of its own, where it is one: its slices, each laid at a column's width.</summary>
    public OdtColumnBlock? Columns { get; set; }

    /// <summary>The rows a table repeats at the top of each page it runs onto, where it is one of that table's rows.</summary>
    public List<OdtSlice>? Repeats { get; set; }

    /// <summary>Whether it is one of the rows a table repeats — never repeated before itself.</summary>
    public bool Repeated { get; set; }

    /// <summary>
    /// How it is parted where it does not fit what is left of its page or column — given the room left, as much of it as fits there and the rest
    /// to go on after — or null where it is never parted: a table's row that may break across pages, as LibreOffice lets one by default. The
    /// parting answers null where nothing of it fits the room, or all of it does.
    /// </summary>
    public Func<double, (OdtSlice Head, OdtSlice Tail)?>? Parting { get; set; }

    /// <summary>The same tree placed again: a table's heading row repeated on another page.</summary>
    public OdtSlice Again() => new(() => Tree, Height) { X = X, Source = Source };
}

/// <summary>A block set in columns of its own: how the columns stand, and its slices, each laid at a column's width.</summary>
internal sealed record OdtColumnBlock(OdtColumns Columns, double Width, bool Balanced, List<OdtSlice> Slices);

/// <summary>A frame placed on the page its anchor lands on: its tree, and where on the page it stands — or in its body, from its top.</summary>
internal sealed record OdtFloat(LayoutTree Tree, double X, double Y, double Width, double Height, bool OnPage, bool Behind, int? Page)
{
    /// <summary>Whether it stands beside the page rather than on it — a comment — level with where its anchor lands.</summary>
    public bool Margin { get; init; }
}

/// <summary>One page: what it is set on, its number, what was placed in its body and where, and its footnotes and frames.</summary>
internal sealed class OdtPage(OdtMasterPage? master, OdtPageLook look, int number, bool first)
{
    public OdtMasterPage? Master { get; } = master;

    public OdtPageLook Look { get; } = look;

    public int Number { get; } = number;

    /// <summary>Whether it is the first page of its master page — which shows the master's first-page header and footer, where it has them.</summary>
    public bool First { get; } = first;

    /// <summary>Whether it is a left-hand page: an even one.</summary>
    public bool Left => Number % 2 == 0;

    public List<(OdtSlice Slice, double X, double Y)> Placed { get; } = [];

    public List<OdtSlice> Notes { get; } = [];

    public List<OdtFloat> Floats { get; } = [];

    /// <summary>Where its body starts and ends, down the page, and how tall its header and footer stand.</summary>
    public double BodyTop { get; set; }

    public double BodyBottom { get; set; }

    public double NotesHeight => Notes.Sum(note => note.Height);
}

public sealed partial class OdtBuilder
{
    /// <summary>The page number and count fields say, while a header or a footer of one page is laid — null for the document's body.</summary>
    private (int Number, int Count)? _fields;

    // ── Filling the pages ───────────────────────────────────────────────────

    /// <summary>The document's text laid into slices, a block at a time at the width of the page it starts on, and the slices into pages.</summary>
    private List<OdtPage> Paginate(OdtDocumentNode document)
    {
        var text = TextPart()!;
        var filling = new Filling(this, document.Sheet);

        return filling.Fill([.. Elements(text)], () => _endnotes);
    }

    /// <summary>A slice standing for nothing but a break before what follows.</summary>
    private OdtSlice Breaking(OdtBreak broken)
    {
        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Box, stops: LayoutStops.None);
        into.Close();

        return new OdtSlice(into.Seal(), 0) { BreakBefore = broken };
    }

    /// <summary>How wide column <paramref name="column"/> of a page of <paramref name="look"/> is, in the layout's units.</summary>
    private double Area(OdtPageLook look, int column) => Areas(look)[column].Width;

    /// <summary>Where each column of a page's body stands across it, and how wide each is — in the layout's units.</summary>
    private List<(double X, double Width)> Areas(OdtPageLook look)
    {
        var left = (look.Box.MarginLeft + (look.Box.BorderLeft?.Width ?? 0) + look.Box.PaddingLeft) * K;
        var right = (look.Box.MarginRight + (look.Box.BorderRight?.Width ?? 0) + look.Box.PaddingRight) * K;
        var room = Math.Max(look.Width * K - left - right, K * 36);

        return Columned(look.Columns, left, room);
    }

    /// <summary>The columns <paramref name="columns"/> sets in <paramref name="room"/> from <paramref name="left"/>.</summary>
    private List<(double X, double Width)> Columned(OdtColumns columns, double left, double room)
    {
        if (columns.Count < 2) return [(left, room)];

        var shares = columns.Each.Sum(each => each.Share);
        var areas = new List<(double, double)>();
        var at = left;

        foreach (var (share, before, after) in columns.Each)
        {
            var whole = room * share / Math.Max(shares, 1e-9);
            areas.Add((at + (before * K), Math.Max(whole - ((before + after) * K), K * 12)));
            at += whole;
        }

        return areas;
    }

    /// <summary>One filling of pages with slices, a slice at a time.</summary>
    private sealed class Filling(OdtBuilder builder, OdtStyleSheet sheet)
    {
        private readonly List<OdtPage> _pages = [];
        private OdtPage _page = null!;
        private List<(double X, double Width)> _areas = [];
        private int _column;
        private double _y;

        /// <summary>What has been placed in the column being filled, which a slice that cannot be parted from it takes onwards with it.</summary>
        private readonly List<int> _inColumn = [];

        /// <summary>
        /// The pages <paramref name="blocks"/> fill: each block's breaks taken before it is laid, so it is laid at the width of the column it
        /// starts in, and its slices placed in turn — then <paramref name="last"/>, the endnotes gathered while laying them, on a page of their own.
        /// </summary>
        public List<OdtPage> Fill(IReadOnlyList<ContentPart> blocks, Func<List<OdtSlice>> last)
        {
            Begin(sheet.FirstMaster, 1);

            var waiting = new LinkedList<OdtSlice>();

            foreach (var block in blocks)
            {
                var (master, number, broken) = builder.Leading(block);
                Broken(master, number, broken);

                builder._noteWidth = _areas[^1].X + _areas[^1].Width - _areas[0].X;

                var slices = builder.Block(block, _areas[_column].Width);

                // What breaks before the block was taken before it was laid.
                if (slices.Count > 0) (slices[0].Master, slices[0].PageNumber, slices[0].BreakBefore) = (null, null, OdtBreak.None);

                foreach (var slice in slices) waiting.AddLast(slice);
                Drain(waiting);
            }

            if (last() is { Count: > 0 } notes)
            {
                Broken(null, null, OdtBreak.Page);
                foreach (var note in notes) waiting.AddLast(note);
                Drain(waiting);
            }

            // A frame anchored to a page by its number goes on that page, wherever its anchor landed.
            foreach (var page in _pages)
                foreach (var drift in page.Floats.Where(drift => drift.Page is { } number && number != page.Number).ToList())
                {
                    page.Floats.Remove(drift);
                    if (_pages.FirstOrDefault(other => other.Number == drift.Page) is { } own) own.Floats.Add(drift);
                }

            return _pages;
        }

        private void Drain(LinkedList<OdtSlice> waiting)
        {
            while (waiting.First is { } next)
            {
                waiting.RemoveFirst();
                Place(next.Value, waiting);
            }
        }

        /// <summary>
        /// What a block says breaks before it, taken: a master page of its own starts a page on it — or becomes the first page's, where
        /// nothing stands on that yet — a page break starts a page, a column break the next column.
        /// </summary>
        private void Broken(string? master, int? number, OdtBreak broken)
        {
            var empty = AtTop && _column == 0;

            if (master is not null && sheet.Master(master) is { } named)
            {
                if (empty && _page.Placed.Count == 0)
                {
                    if (_page.Master != named || number is not null)
                    {
                        _pages.RemoveAt(_pages.Count - 1);
                        Begin(named, number ?? (_pages.Count == 0 ? 1 : _pages[^1].Number + 1));
                    }
                }
                else
                {
                    NextPage(master, number);
                }

                return;
            }

            if (broken == OdtBreak.Page && !empty) NextPage(number: number);
            else if (broken == OdtBreak.Column && !AtTop) NextArea();
        }

        private void Begin(OdtMasterPage? master, int number)
        {
            // A left-hand page — an even one — of a mirrored layout has its margins the other way round.
            var look = (master?.Page ?? OdtPageLook.Usual).Facing(left: number % 2 == 0);
            var first = _pages.Count == 0 || _page.Master != master;

            _page = new OdtPage(master, look, number, first);
            _pages.Add(_page);

            _areas = builder.Areas(look);
            _column = 0;
            _inColumn.Clear();

            var k = builder.K;
            _page.BodyTop = (look.Box.MarginTop + (look.Box.BorderTop?.Width ?? 0) + look.Box.PaddingTop) * k + builder.RegionHeight(_page, header: true);
            _page.BodyBottom = (look.Height - look.Box.MarginBottom - (look.Box.BorderBottom?.Width ?? 0) - look.Box.PaddingBottom) * k
                               - builder.RegionHeight(_page, header: false);

            _y = _page.BodyTop;
        }

        /// <summary>The page after this one: on the master page this one's names next, numbered on.</summary>
        private void NextPage(string? master = null, int? number = null)
        {
            var next = master is not null ? sheet.Master(master) ?? _page.Master : _page.Master is { } current ? sheet.Master(current.Next) ?? current : null;
            Begin(next, number ?? _page.Number + 1);
        }

        /// <summary>The next column of this page, or the first of the next page.</summary>
        private void NextArea()
        {
            if (_column + 1 < _areas.Count)
            {
                _column++;
                _inColumn.Clear();
                _y = _page.BodyTop;
                return;
            }

            NextPage();
        }

        private bool AtTop => _inColumn.Count == 0;

        /// <summary>
        /// Whether what comes next opens the column: nothing stands in it yet, or nothing but a table's rows repeated over it — a row too tall for a
        /// page under its table's headings goes there all the same, as it would at the top, rather than onwards under them for ever.
        /// </summary>
        private bool Opening => _inColumn.TrueForAll(at => _page.Placed[at].Slice.Repeated);

        private double Room => _page.BodyBottom - _page.NotesHeight - NoteRule;

        private double NoteRule => _page.Notes.Count == 0 ? 0 : (_page.Look.Rule.Before + _page.Look.Rule.Width + _page.Look.Rule.After) * builder.K;

        private void Place(OdtSlice slice, LinkedList<OdtSlice> waiting)
        {
            // A break inside a block — a table's row on a page of its own — is taken where the slice comes.
            if (slice.BreakBefore != OdtBreak.None || slice.Master is not null) Broken(slice.Master, slice.PageNumber, slice.BreakBefore);

            if (slice.Columns is { } block)
            {
                Columned(slice, block);
                return;
            }

            var before = AtTop ? 0 : slice.Before;
            var notes = slice.Notes?.Sum(note => note.Height) ?? 0;
            var rule = notes > 0 && _page.Notes.Count == 0 ? (_page.Look.Rule.Before + _page.Look.Rule.Width + _page.Look.Rule.After) * builder.K : 0;
            var fits = _y + before + slice.Height <= Room - notes - rule;

            // What may be parted and does not fit goes on in parts: as much as fits here, the rest from the top of the next page or column, under
            // its table's repeated rows.
            if (!fits && slice.Parting?.Invoke(Room - notes - rule - _y - before) is { } parts)
            {
                Put(parts.Head, _areas[_column].X + parts.Head.X, _y + before);
                _y += before + parts.Head.Height;

                waiting.AddFirst(parts.Tail);
                NextArea();
                RepeatHeadings(parts.Tail, waiting);
                return;
            }

            if (!Opening && !fits)
            {
                // What it may not be parted from goes onwards with it, unless that is all this column holds.
                var start = _inColumn.Count;
                while (start > 0 && _page.Placed[_inColumn[start - 1]].Slice.KeepWithNext) start--;

                if (start > 0)
                {
                    for (var at = _inColumn.Count - 1; at >= start; at--)
                    {
                        var (moved, _, _) = _page.Placed[_inColumn[at]];
                        Unplace(_inColumn[at], moved);
                        waiting.AddFirst(moved);
                    }

                    _inColumn.RemoveRange(start, _inColumn.Count - start);
                }

                waiting.AddFirst(slice);
                NextArea();
                RepeatHeadings(waiting.First!.Value, waiting);
                return;
            }

            Put(slice, _areas[_column].X + slice.X, _y + before);
            _y += before + slice.Height + slice.After;

            if (slice.BreakAfter == OdtBreak.Page) NextPage();
            else if (slice.BreakAfter == OdtBreak.Column) NextArea();
        }

        /// <summary>A table's row opening a page it ran onto has the table's repeated rows put before it.</summary>
        private void RepeatHeadings(OdtSlice next, LinkedList<OdtSlice> waiting)
        {
            if (next.Repeats is not { Count: > 0 } heading || next.Repeated) return;

            for (var at = heading.Count - 1; at >= 0; at--)
            {
                var again = heading[at].Again();
                again.Repeated = true;
                again.KeepWithNext = true;
                waiting.AddFirst(again);
            }
        }

        private void Put(OdtSlice slice, double x, double y)
        {
            _page.Placed.Add((slice, x, y));
            _inColumn.Add(_page.Placed.Count - 1);

            if (slice.Notes is { } notes) _page.Notes.AddRange(notes);
            if (slice.Floats is { } floats)
                foreach (var drift in floats)
                    _page.Floats.Add(drift.OnPage ? drift
                        : drift.Margin ? drift with { X = (_page.Look.Width * builder.K) + PageMargin, Y = drift.Y + y }
                        : drift with { X = drift.X + x, Y = drift.Y + y });
        }

        private void Unplace(int index, OdtSlice slice)
        {
            _page.Placed.RemoveAt(index);

            if (slice.Notes is { } notes) foreach (var note in notes) _page.Notes.Remove(note);
            if (slice.Floats is { Count: > 0 }) _page.Floats.RemoveAll(drift => slice.Floats.Any(own => ReferenceEquals(own.Tree, drift.Tree)));
        }

        /// <summary>
        /// A block set in columns of its own, from where the page has got to: balanced, each column as tall as the block needs over its
        /// columns, or each filled to the foot of the page — and what does not fit carried onto the next page in the same columns.
        /// </summary>
        private void Columned(OdtSlice slice, OdtColumnBlock block)
        {
            var left = _areas[_column].X + slice.X;
            var areas = builder.Columned(block.Columns, left, block.Width);
            var queue = new Queue<OdtSlice>(block.Slices);

            while (queue.Count > 0)
            {
                var top = _y + (AtTop ? 0 : slice.Before);
                var room = Room - top;
                var total = queue.Sum(each => each.Before + each.Height + each.After);
                var limit = block.Balanced ? Math.Min(room, Math.Max(total / areas.Count, queue.Max(each => each.Height))) : room;
                var deepest = top;

                for (var column = 0; column < areas.Count && queue.Count > 0; column++)
                {
                    var y = top;
                    var placed = 0;

                    while (queue.Count > 0)
                    {
                        var next = queue.Peek();
                        var before = placed == 0 ? 0 : next.Before;

                        // The last column takes what is left where balancing leaves something over and the page has room for it.
                        var stops = column == areas.Count - 1 ? room : limit;
                        if (placed > 0 && y + before + next.Height - top > stops) break;

                        queue.Dequeue();
                        Put(next, areas[column].X + next.X, y + before);
                        y += before + next.Height + next.After;
                        placed++;
                    }

                    deepest = Math.Max(deepest, y);
                }

                _y = deepest;
                _inColumn.Clear();
                _inColumn.Add(_page.Placed.Count - 1);

                if (queue.Count > 0) NextPage();
            }

            _y += slice.After;
        }
    }

    // ── Headers and footers ─────────────────────────────────────────────────

    private readonly Dictionary<(OdtMasterPage, bool Header, bool First, bool Left), double> _regionHeights = [];

    /// <summary>How tall a page's header or footer stands, with the room between it and the body — laid once for each master page.</summary>
    private double RegionHeight(OdtPage page, bool header)
    {
        if (page.Master is not { } master) return 0;

        var key = (master, header, page.First, page.Left);
        if (_regionHeights.TryGetValue(key, out var known)) return known;

        if (RegionPart(master, page, header) is not { } part) return _regionHeights[key] = 0;

        // A master page's header is shown whether or not its page's layout says how it is set.
        var region = (header ? page.Look.Header : page.Look.Footer) ?? OdtRegionLook.Bare;

        _fields = (page.Number, Math.Max(page.Number, 1));
        var width = RegionWidth(page, region);
        var laid = Blocks(part, width).Sum(slice => slice.Before + slice.Height + slice.After);
        _fields = null;

        var height = region.Height is { } exact ? exact * K : Math.Max(region.MinHeight * K, laid + (region.Box.Down * K));
        return _regionHeights[key] = height + (region.Spacing * K);
    }

    private double RegionWidth(OdtPage page, OdtRegionLook region) =>
        Math.Max(((page.Look.Width - page.Look.Box.MarginLeft - page.Look.Box.MarginRight - region.Box.MarginLeft - region.Box.MarginRight) * K)
                 - (region.Box.Across * K), K * 36);

    private Dictionary<string, ContentPart>? _masterParts;

    /// <summary>The part a page's header or footer is laid from: the region its master page shows on a page like it, found by their names.</summary>
    private ContentPart? RegionPart(OdtMasterPage master, OdtPage page, bool header)
    {
        if (_masterParts is null)
        {
            _masterParts = new Dictionary<string, ContentPart>(StringComparer.Ordinal);

            foreach (var root in Elements(Reading.Root))
                if (Child(root, OdtNames.Office.MasterStyles) is { } masters)
                    foreach (var each in Elements(masters))
                        if (Element(each)[OdtNames.Style.Name] is { } name) _masterParts.TryAdd(name, each);
        }

        var region = header ? master.Header(page.First, page.Left) : master.Footer(page.First, page.Left);

        return region is { } named && _masterParts.TryGetValue(master.Name, out var part) ? Child(part, named) : null;
    }

    // ── Putting the pages down ──────────────────────────────────────────────

    /// <summary>
    /// The pages put down one under another. Where the host asks for only what the reader reaches (<see cref="ContentBuilder.ReaderReach"/>),
    /// only the pages it reaches — and those holding a place it names — are laid whole; every other is its paper alone, as tall as it is, and
    /// none of its lines is set. What was laid is said as the stretches of source its pages were drawn from.
    /// </summary>
    private Laid Emit(List<OdtPage> pages)
    {
        var asked = ReaderReach;
        var into = new LayoutBuilder(Medium);
        into.Open(OdtPieceKinds.Pages, Reading.Root, stops: LayoutStops.None);

        var placed = asked is null ? null : Placed(pages, asked);
        var stretches = new List<(int Start, int End)>();
        var (wide, tall) = (0.0, 0.0);

        for (var index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            var paper = new LayoutRect(0, 0, page.Look.Width * K, page.Look.Height * K);
            var top = tall + PageMargin;

            var laid = asked is null || (top < asked.Bottom && top + paper.Height > asked.Top) || placed!.ContainsKey(index);

            into.Open(OdtPieceKinds.Page, at: new LayoutPoint(PageMargin, top), stops: LayoutStops.None);
            into.PageOn(paper);

            Papered(into, page, paper);

            if (laid)
            {
                foreach (var drift in page.Floats.Where(drift => drift.Behind)) Floated(into, drift);

                Region(into, page, pages.Count, header: true);

                // The body and its notes are laid knowing the page they stand on, for the page numbers written in them.
                _fields = (page.Number, pages.Count);

                into.Open(OdtPieceKinds.Body, stops: LayoutStops.None);
                foreach (var (slice, x, y) in page.Placed) into.Graft(slice.Tree, new LayoutPoint(x, y));
                Separated(into, page);
                into.Close();

                Noted(into, page);
                _fields = null;
                Region(into, page, pages.Count, header: false);

                foreach (var drift in page.Floats.Where(drift => !drift.Behind)) Floated(into, drift);

                if (asked is not null && Stretch(page, placed!.GetValueOrDefault(index)) is { } stretch) stretches.Add(stretch);
            }
            else
            {
                into.Covers(paper);
            }

            into.Close();

            var beside = laid ? page.Floats.Where(drift => drift.Margin).Select(drift => drift.X + drift.Width).DefaultIfEmpty(paper.Width).Max() : paper.Width;
            wide = Math.Max(wide, Math.Max(paper.Width, beside) + (2 * PageMargin));
            tall += paper.Height + (2 * PageMargin);
        }

        into.Close();

        return new Laid(into.Seal(), Math.Max(wide, 1), Math.Max(tall, 1), _trouble)
        {
            Reached = asked is null ? null : new LayoutReached(asked.Top, asked.Bottom, Merged(stretches)),
        };
    }

    /// <summary>
    /// Which page each place the host names stands on, with the places it holds: the page drawn from the stretch of source the place is in —
    /// or, for a place between what any page draws, the first page drawn from past it, else the last.
    /// </summary>
    private static Dictionary<int, List<int>> Placed(List<OdtPage> pages, LayoutReach asked)
    {
        var placed = new Dictionary<int, List<int>>();

        foreach (var place in asked.Places)
        {
            var on = pages.Count - 1;

            for (var index = 0; index < pages.Count; index++)
                if (Stretch(pages[index], null) is { } stretch && stretch.End >= place)
                {
                    on = index;
                    break;
                }

            if (on < 0) continue;
            if (!placed.TryGetValue(on, out var held)) placed[on] = held = [];
            held.Add(place);
        }

        return placed;
    }

    /// <summary>The stretch of source a page's body is drawn from, reaching the places laid with it — or null for a page drawn from none.</summary>
    private static (int Start, int End)? Stretch(OdtPage page, List<int>? places)
    {
        int? start = null, end = null;

        foreach (var (slice, _, _) in page.Placed)
            if (slice.Source is { } source)
            {
                start = Math.Min(start ?? source.Start, source.Start);
                end = Math.Max(end ?? source.End, source.End);
            }

        foreach (var place in places ?? [])
        {
            start = Math.Min(start ?? place, place);
            end = Math.Max(end ?? place, place);
        }

        return start is { } from && end is { } to ? (from, to) : null;
    }

    /// <summary>Stretches in order, those that meet or overlap made one.</summary>
    private static List<(int Start, int End)> Merged(List<(int Start, int End)> stretches)
    {
        var merged = new List<(int Start, int End)>();

        foreach (var (start, end) in stretches.OrderBy(stretch => stretch.Start))
        {
            if (merged.Count > 0 && start <= merged[^1].End) merged[^1] = (merged[^1].Start, Math.Max(merged[^1].End, end));
            else merged.Add((start, end));
        }

        return merged;
    }

    /// <summary>The page's paper: its colour or white, a faint edge round it, and what its layout washes and rules inside its margins.</summary>
    private void Papered(LayoutBuilder into, OdtPage page, LayoutRect paper)
    {
        var box = page.Look.Box;

        into.Draw(new WashMark(paper, Ink(Paper)));
        into.Draw(new GeometryMark(Medium.Rectangle(paper), null, Medium.Stroke(Ink(0x40000000), 1)));

        var inner = new LayoutRect(box.MarginLeft * K, box.MarginTop * K, (page.Look.Width - box.MarginLeft - box.MarginRight) * K,
                                   (page.Look.Height - box.MarginTop - box.MarginBottom) * K);

        // A page's background covers what stands inside its margins, or the whole sheet where its layout says so.
        var behind = page.Look.BackgroundFull || (box.MarginLeft == 0 && box.MarginTop == 0) ? paper : inner;
        if (box.Background is { } wash) into.Draw(new WashMark(behind, Ink(wash)));
        Backdropped(into, box.Backdrop, behind);

        Bordered(into, box, inner);
    }

    /// <summary>The lines a box draws round <paramref name="rect"/>.</summary>
    internal void Bordered(LayoutBuilder into, OdtBoxLook box, LayoutRect rect)
    {
        if (!box.Bordered) return;

        Side(box.BorderTop, new LayoutPoint(rect.X, rect.Y), new LayoutPoint(rect.Right, rect.Y));
        Side(box.BorderBottom, new LayoutPoint(rect.X, rect.Bottom), new LayoutPoint(rect.Right, rect.Bottom));
        Side(box.BorderLeft, new LayoutPoint(rect.X, rect.Y), new LayoutPoint(rect.X, rect.Bottom));
        Side(box.BorderRight, new LayoutPoint(rect.Right, rect.Y), new LayoutPoint(rect.Right, rect.Bottom));

        void Side(OdtBorder? border, LayoutPoint from, LayoutPoint to)
        {
            if (border is not { } drawn) return;

            var thick = Math.Max(drawn.Width * K, 0.75);
            ReadOnlySpan<double> dashes = drawn.Style switch
            {
                OdtLine.Dotted => [1, 2],
                OdtLine.Dashed => [4, 2],
                _ => default,
            };

            into.Draw(new GeometryMark(Medium.Line(from, to), null, Medium.Stroke(Ink(drawn.Colour), thick, dashes)));

            if (drawn.Style == OdtLine.Double)
            {
                var (dx, dy) = from.X == to.X ? (thick * 2, 0.0) : (0.0, thick * 2);
                into.Draw(new GeometryMark(Medium.Line(new LayoutPoint(from.X + dx, from.Y + dy), new LayoutPoint(to.X + dx, to.Y + dy)), null,
                                           Medium.Stroke(Ink(drawn.Colour), thick)));
            }
        }
    }

    /// <summary>The page's header or footer, laid for this page — its page number and the document's page count as they are here.</summary>
    private void Region(LayoutBuilder into, OdtPage page, int count, bool header)
    {
        if (page.Master is not { } master) return;

        if (RegionPart(master, page, header) is not { } part) return;

        var region = (header ? page.Look.Header : page.Look.Footer) ?? OdtRegionLook.Bare;

        _fields = (page.Number, count);
        var width = RegionWidth(page, region);
        var slices = Blocks(part, width);
        _fields = null;

        var height = RegionHeight(page, header) - (region.Spacing * K);
        var x = (page.Look.Box.MarginLeft + region.Box.MarginLeft) * K;
        var top = header
            ? page.Look.Box.MarginTop * K
            : (page.Look.Height - page.Look.Box.MarginBottom) * K - height;

        into.Open(header ? OdtPieceKinds.Header : OdtPieceKinds.Footer, part, new LayoutPoint(x, top), LayoutStops.None);

        var frame = new LayoutRect(0, 0, width + (region.Box.Across * K), height);
        if (region.Box.Background is { } wash) into.Draw(new WashMark(frame, Ink(wash)));
        Bordered(into, region.Box, frame);

        var y = ((region.Box.BorderTop?.Width ?? 0) + region.Box.PaddingTop) * K;
        var inset = ((region.Box.BorderLeft?.Width ?? 0) + region.Box.PaddingLeft) * K;

        foreach (var slice in slices)
        {
            y += slice.Before;
            into.Graft(slice.Tree, new LayoutPoint(inset + slice.X, y));
            y += slice.Height + slice.After;
        }

        into.Close();
    }

    /// <summary>The line drawn down each gap between a page's columns, where its layout draws one.</summary>
    private void Separated(LayoutBuilder into, OdtPage page)
    {
        if (page.Look.Columns is not { Separator: { } line } columns || columns.Count < 2) return;

        var areas = Areas(page.Look);
        for (var at = 1; at < areas.Count; at++)
        {
            var x = (areas[at - 1].X + areas[at - 1].Width + areas[at].X) / 2;
            into.Draw(new GeometryMark(Medium.Line(new LayoutPoint(x, page.BodyTop), new LayoutPoint(x, page.BodyBottom)), null,
                                       Medium.Stroke(Ink(line.Colour), Math.Max(line.Width * K, 0.75))));
        }
    }

    /// <summary>The page's footnotes at its foot, under the line the layout draws over them.</summary>
    private void Noted(LayoutBuilder into, OdtPage page)
    {
        if (page.Notes.Count == 0) return;

        var rule = page.Look.Rule;
        var areas = Areas(page.Look);
        var left = areas[0].X;
        var width = areas[^1].X + areas[^1].Width - left;
        var top = page.BodyBottom - page.NotesHeight - ((rule.Before + rule.Width + rule.After) * K);

        into.Open(OdtPieceKinds.Notes, at: new LayoutPoint(left, top), stops: LayoutStops.None);

        var length = width * rule.Share;
        var x = rule.Adjustment switch { "center" => (width - length) / 2, "right" => width - length, _ => 0 };
        var y = rule.Before * K;

        if (rule.Width > 0) into.Draw(new RuleMark(new LayoutRect(x, y, length, Math.Max(rule.Width * K, 0.75)), Ink(rule.Colour)));
        y += (rule.Width + rule.After) * K;

        foreach (var note in page.Notes)
        {
            into.Graft(note.Tree, new LayoutPoint(note.X, y));
            y += note.Height;
        }

        into.Close();
    }

    private static void Floated(LayoutBuilder into, OdtFloat drift) => into.Graft(drift.Tree, new LayoutPoint(drift.X, drift.Y));
}
