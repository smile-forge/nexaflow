using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Odt.Stages;

namespace Nexaflow.Markdown.Layout.Odt;

public sealed partial class OdtBuilder
{
    /// <summary>The page number and count fields say, while a header or a footer of one page is laid — null for the document's body.</summary>
    private (int Number, int Count)? _fields;

    // ── Filling the pages ───────────────────────────────────────────────────

    /// <summary>
    /// The document's text laid into slices, a block at a time at the width of the page it starts on, and the slices into pages — filled again
    /// only from a page an edit can reach, where the last filling of the document is kept (<see cref="KeptFilling"/>), and taking that filling's
    /// pages after the edit as they were once a page starts as one of them did. Where the host asks for only what the reader reaches, the pages
    /// are filled only until they pass it, and a later laying reaching further goes on from there.
    /// </summary>
    private List<OdtPage> Paginate(OdtDocumentNode document)
    {
        var text = TextPart()!;
        var basis = new FillingBasis(K, IsReadOnly, document.Sheet, document.Settings, Pictures, Changes, Style, Medium);
        var kept = Memory?.Recalled<KeptFilling>(typeof(Filling));

        var filled = new Filling(this, document.Sheet, kept is { Spent: false } && kept.Basis.Equals(basis) ? kept : null, ReaderReach)
            .Fill(new OdtBlocks(text, kept?.Blocks), () => _endnotes, basis);


        Memory?.Keep(typeof(Filling), filled);
        _pagesFilled = filled;
        return filled.Pages;
    }

    /// <summary>The filling this laying's pages came to.</summary>
    private KeptFilling? _pagesFilled;

    /// <summary>The blocks on pages taken from an earlier filling recalled already, each once.</summary>
    private readonly HashSet<int> _rearmed = [];

    /// <summary>
    /// Block <paramref name="block"/>, which stands on a page taken from an earlier filling, recalled as it is kept: each slice of it that let go of
    /// its measuring laid again from the block as this reading has it, where the page asks for it.
    /// </summary>
    private void Rearmed(int block)
    {
        if (_pagesFilled is not { } filled || !_rearmed.Add(block)) return;

        RecalledBlock(filled.Blocks[block], filled.Width[block], filled.NoteWidth[block]);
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

    /// <summary>
    /// One filling of pages with slices, a slice at a time — going on from the last filling of the document where it is kept (<see cref="KeptFilling"/>):
    /// its pages before the first an edit can reach taken as they were, the pages filled again from there, and its pages after the edit taken as they
    /// were from the first page that starts as one of them did. Asked for only what the reader reaches (<paramref name="asked"/>), it stops before a
    /// block once the page it would start on stands wholly below that and no place asked for is in that block or past it.
    /// </summary>
    private sealed class Filling(OdtBuilder builder, OdtStyleSheet sheet, KeptFilling? kept, LayoutReach? asked)
    {
        private readonly List<OdtPage> _pages = [];
        private OdtPage _page = null!;
        private List<(double X, double Width)> _areas = [];
        private int _column;
        private double _y;

        /// <summary>What has been placed in the column being filled, which a slice that cannot be parted from it takes onwards with it.</summary>
        private readonly List<int> _inColumn = [];

        /// <summary>The text's blocks, in order.</summary>
        private OdtBlocks _blocks = null!;

        /// <summary>Which block is being handed to the pages, and its slices as they were handed — what says whether a page starts clean.</summary>
        private int _ordinal = -1;
        private List<OdtSlice> _current = [];

        /// <summary>For each block: the page its last slice stands on, how many endnotes were gathered before it, and the room it and its notes were laid in.</summary>
        private int[] _lastPage = [];
        private int[] _endnotesBefore = [];
        private double[] _width = [];
        private double[] _noteWidth = [];

        /// <summary>Whether a frame anchored to a page by its number was placed, which moves after the filling to the page it names.</summary>
        private bool _anchored;

        /// <summary>
        /// What the kept filling says of this one: the last of this filling's blocks the edit reached, how many places further on the blocks after it
        /// stand, how far along the source, and the kept pages each start of a block after the edit is first in — or nothing, where it keeps none.
        /// </summary>
        private int _changedTo = int.MaxValue;
        private int _along;
        private int _by;
        /// <summary>
        /// The first of the kept filling's blocks after the edit that every block from it on is the very block it was — or -1 where the edit reached the
        /// last — and how far the walk through the kept pages a page of this filling can take over from has gone (<see cref="KeptStart"/>).
        /// </summary>
        private int _untouched = -1;
        private int _keptAt;

        /// <summary>The kept page this filling took the pages from, where it took them.</summary>
        private int? _joined;

        /// <summary>The first block no page was filled with, where the filling stopped short of the text's end.</summary>
        private int? _stopped;

        /// <summary>
        /// The block before which the filling may not stop: as far as the kept filling filled, so pages a reader has been to stay filled and a laying
        /// with nothing changed fills what it filled — none, where nothing is kept.
        /// </summary>
        private int _fillTo;

        /// <summary>How tall the first <see cref="_measured"/> pages stand, each with its margins — what says where the page being filled stands.</summary>
        private double _tall;
        private int _measured;

        /// <summary>
        /// The pages <paramref name="blocks"/> fill: each block's breaks taken before it is laid, so it is laid at the width of the column it
        /// starts in, and its slices placed in turn — then <paramref name="last"/>, the endnotes gathered while laying them, on a page of their own.
        /// </summary>
        public KeptFilling Fill(OdtBlocks blocks, Func<List<OdtSlice>> last, FillingBasis basis)
        {
            _blocks = blocks;
            // The same blocks in number as the kept filling's take over what it says of each, written over only where this filling lays them; any other
            // count of blocks says it afresh.
            if (kept is not null && kept.Blocks.Count == blocks.Count && kept.Handed() is { } facts)
            {
                (_lastPage, _endnotesBefore, _width, _noteWidth) = facts;
            }
            else
            {
                (_lastPage, _endnotesBefore, _width, _noteWidth) = (new int[blocks.Count], new int[blocks.Count], new double[blocks.Count], new double[blocks.Count]);
                Array.Fill(_lastPage, -1);
            }

            var waiting = new LinkedList<OdtSlice>();
            var (from, slice) = Resumed();

            if (slice > 0)
            {
                Resume(from, slice, waiting);
                from++;
            }

            for (var at = from; at < blocks.Count && _joined is null; at++)
            {
                if (Enough(at))
                {
                    _stopped = at;
                    break;
                }

                Lay(at, waiting);
            }

            // The endnotes stand after the last block, and a frame goes to the page its number names, only once every block is on a page.
            if (_joined is null && _stopped is null)
            {
                if (last() is { Count: > 0 } notes)
                {
                    Broken(null, null, OdtBreak.Page);
                    _ordinal = -1;
                    foreach (var note in notes) waiting.AddLast(note);
                    Drain(waiting);
                }

                // A frame anchored to a page by its number goes on that page, wherever its anchor landed.
                if (_anchored)
                    foreach (var page in _pages)
                        foreach (var drift in page.Floats.Where(drift => drift.Page is { } number && number != page.Number).ToList())
                        {
                            page.Floats.Remove(drift);
                            if (_pages.FirstOrDefault(other => other.Number == drift.Page) is { } own) own.Floats.Add(drift);
                        }
            }

            var endnotes = builder._endnotes.ConvertAll(note => (Note: note, Block: note.PlacedFor));
            if (_joined is { } joined && kept is not null) endnotes.AddRange(kept.Endnotes.Skip(builder._endnotes.Count).Select(held => (held.Note, held.Block + _along)));

            return new KeptFilling
            {
                Pages = _pages,
                Blocks = blocks,
                LastPage = _lastPage,
                EndnotesBefore = _endnotesBefore,
                Width = _width,
                NoteWidth = _noteWidth,
                Endnotes = endnotes,
                Basis = basis,
                Settled = builder._trouble.Count == 0 && !_anchored && endnotes.TrueForAll(held => held.Note.OfKeptBlock),

                // Pages taken from a kept filling that stopped stop where it did.
                Stopped = _joined is not null ? kept!.Stopped + _along : _stopped,
            };
        }

        /// <summary>
        /// Whether the pages filled so far are enough for what the host asked for, before block <paramref name="at"/>: the kept filling's blocks are on
        /// pages again (<see cref="_fillTo"/>), the page the block would start on stands wholly below the height asked for, and every place asked for
        /// stands before the block.
        /// </summary>
        private bool Enough(int at)
        {
            if (asked is null || at < _fillTo || Top() <= asked.Bottom) return false;

            var start = _blocks[at].Start;
            foreach (var place in asked.Places)
                if (place >= start) return false;

            return true;
        }

        /// <summary>
        /// Where the paper of the page being filled stands, as the pages are put down one under another — the pages before it summed once each, a
        /// page taken away being only ever the last.
        /// </summary>
        private double Top()
        {
            if (_measured > _pages.Count - 1) (_tall, _measured) = (0, 0);

            for (; _measured < _pages.Count - 1; _measured++) _tall += builder.PageTall(_pages[_measured]);

            return _tall + PageMargin;
        }

        /// <summary>
        /// Where filling begins — a block, and which of its slices — having taken the kept filling's pages before the first page an edit can reach as
        /// they were: the page holding the last slice of the last block before the edit, or the nearest page before it that starts clean, as long as
        /// every page before it holds only what a later reading can put down again. Where there is no such page, or nothing is kept, the first block,
        /// on a first page of its own.
        /// </summary>
        private (int Block, int Slice) Resumed()
        {
            if (kept is null)
            {
                Begin(sheet.FirstMaster, 1);
                return (0, 0);
            }

            var (was, now) = (kept.Blocks, _blocks);

            // The blocks the edit left as they were, before it and after it: the very blocks they were.
            var same = 0;
            while (same < was.Count && same < now.Count && ReferenceEquals(was.Node(same), now.Node(same))) same++;

            // As far as the kept filling filled: there still, where the edit came after it, else moved along by the blocks the edit made or took away.
            var filledTo = kept.Stopped ?? was.Count;
            _fillTo = Math.Clamp(same >= filledTo ? filledTo : filledTo + (now.Count - was.Count), 0, now.Count);

            if (!kept.Settled || kept.Pages.Count == 0)
            {
                Begin(sheet.FirstMaster, 1);
                return (0, 0);
            }

            var tail = 0;
            while (tail < was.Count - same && tail < now.Count - same && ReferenceEquals(was.Node(was.Count - 1 - tail), now.Node(now.Count - 1 - tail))) tail++;

            (_changedTo, _along) = (now.Count - tail - 1, now.Count - was.Count);
            _by = tail > 0 ? now[^1].Start - was[^1].Start : 0;

            if (tail > 0) (_untouched, _keptAt) = (was.Count - tail, WholeFrom());

            // The page holding the end of the last block before the edit — what the edit can change no page before.
            var reach = -1;
            for (var block = same - 1; block >= 0 && reach < 0; block--) reach = kept.LastPage[block];

            var whole = 0;
            while (whole < kept.Pages.Count && kept.Pages[whole].WholeKept) whole++;

            var page = Math.Min(reach, whole);
            while (page > 0 && kept.Pages[page].StartNow is null) page--;

            if (page <= 0)
            {
                Begin(sheet.FirstMaster, 1);
                return (0, 0);
            }

            _pages.EnsureCapacity(kept.Pages.Count);
            for (var at = 0; at < page; at++) _pages.Add(kept.Pages[at].ForReading(now, 0, 0));
            _page = _pages[^1];

            var (from, slice) = kept.Pages[page].StartNow!.Value;
            if (!ReferenceEquals(kept.LastPage, _lastPage))
            {
                Array.Copy(kept.LastPage, _lastPage, from);
                Array.Copy(kept.EndnotesBefore, _endnotesBefore, from);
                Array.Copy(kept.Width, _width, from);
                Array.Copy(kept.NoteWidth, _noteWidth, from);
            }

            // The endnotes the blocks before it gathered, put down for this reading.
            foreach (var (note, block) in kept.Endnotes.Take(kept.EndnotesBefore[from]))
            {
                var again = note.MovedTo(new OdtMove(was[block], now[block]));
                again.PlacedFor = block;
                builder._endnotes.Add(again);
            }

            Begin(kept.Pages[page].Master, kept.Pages[page].Number);
            return (from, slice);
        }

        /// <summary>
        /// The first of the kept pages from which every page holds only what can be put down again — the pages a page of this filling can take over from.
        /// </summary>
        private int WholeFrom()
        {
            var at = kept!.Pages.Count;
            while (at > 0 && kept.Pages[at - 1].WholeKept) at--;

            return at;
        }

        /// <summary>
        /// The kept page a page of this filling starting at <paramref name="start"/> can take over from: one starting clean with a block the edit left as it
        /// was — at or after <see cref="_untouched"/> in the kept filling's blocks — every page from it on holding only what can be put down again; or null
        /// where none starts so. The kept pages are walked once, in step with the pages this filling begins, whose starts only grow.
        /// </summary>
        private int? KeptStart((int Block, int Slice) start)
        {
            for (; _keptAt < kept!.Pages.Count; _keptAt++)
            {
                if (kept.Pages[_keptAt].StartNow is not { } was || was.Block < _untouched) continue;

                var now = (Block: was.Block + _along, was.Slice);
                if (now == start) return _keptAt;
                if (now.Block > start.Block || (now.Block == start.Block && now.Slice > start.Slice)) return null;
            }

            return null;
        }

        /// <summary>Block <paramref name="at"/>, its breaks taken and laid at the width of where it lands, handed to the pages.</summary>
        private void Lay(int at, LinkedList<OdtSlice> waiting)
        {
            var block = _blocks[at];
            var (master, number, broken) = builder.Leading(block);
            Broken(master, number, broken);

            builder._noteWidth = _areas[^1].X + _areas[^1].Width - _areas[0].X;

            var slices = Laid(at, _areas[_column].Width, builder._noteWidth);

            // What breaks before the block was taken before it was laid.
            if (slices.Count > 0) (slices[0].Master, slices[0].PageNumber, slices[0].BreakBefore) = (null, null, OdtBreak.None);

            Handed(at, slices, 0, waiting);
        }

        /// <summary>
        /// Block <paramref name="at"/> handed to the pages again from its slice <paramref name="slice"/> on, which a kept page started with — laid as the
        /// kept filling laid it, since everything before it was placed as it was.
        /// </summary>
        private void Resume(int at, int slice, LinkedList<OdtSlice> waiting)
        {
            builder._noteWidth = kept!.NoteWidth[at];
            Handed(at, Laid(at, kept.Width[at], kept.NoteWidth[at]), slice, waiting);
        }

        /// <summary>Block <paramref name="at"/> laid <paramref name="width"/> wide, its notes <paramref name="noteWidth"/>: its slices, and what it gathered said to be its.</summary>
        private List<OdtSlice> Laid(int at, double width, double noteWidth)
        {
            (_lastPage[at], _endnotesBefore[at], _width[at], _noteWidth[at]) = (-1, builder._endnotes.Count, width, noteWidth);

            var slices = builder.Block(_blocks[at], width);
            for (var note = _endnotesBefore[at]; note < builder._endnotes.Count; note++) builder._endnotes[note].PlacedFor = at;

            return slices;
        }

        /// <summary>Block <paramref name="at"/>'s <paramref name="slices"/> from <paramref name="from"/> on, handed to the pages as placed for it.</summary>
        private void Handed(int at, List<OdtSlice> slices, int from, LinkedList<OdtSlice> waiting)
        {
            (_ordinal, _current) = (at, slices);

            for (var index = from; index < slices.Count; index++)
            {
                slices[index].PlacedFor = at;
                waiting.AddLast(slices[index]);
            }

            Drain(waiting);
        }

        private void Drain(LinkedList<OdtSlice> waiting)
        {
            while (_joined is null && waiting.First is { } next)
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
                // A page nothing of the flow stands on yet — at most a frame anchored to it, taking no room — is set on the master asked for
                // rather than left behind blank, the frames going with it.
                if (Bare && _page.Placed.TrueForAll(placed => Roomless(placed.Slice)))
                {
                    if (_page.Master != named || number is not null)
                    {
                        var carried = _page.Placed.ConvertAll(placed => placed.Slice);
                        _pages.RemoveAt(_pages.Count - 1);
                        Begin(named, number ?? (_pages.Count == 0 ? 1 : _pages[^1].Number + 1));

                        foreach (var slice in carried) Put(slice, _areas[_column].X + slice.X, _y);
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

            _page = new OdtPage(master, look, number, first, _blocks);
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
        /// Whether nothing taking room stands on the page yet — at most frames standing in the text between its blocks — so a master page asked
        /// for sets this page rather than the next.
        /// </summary>
        private bool Bare => _column == 0 && _inColumn.TrueForAll(at => Roomless(_page.Placed[at].Slice));

        /// <summary>Whether <paramref name="slice"/> takes no room in the flow: a frame anchored to the page, placed where the flow has got to.</summary>
        private static bool Roomless(OdtSlice slice) => slice.Height == 0 && slice.Before == 0 && slice.After == 0 && slice.Columns is null;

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
                parts.Head.PlacedFor = parts.Tail.PlacedFor = slice.PlacedFor;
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

            // The first slice on a page says how the page starts — and, past the edit, a page starting as a kept one did takes every page from there.
            if (_page.Placed.Count == 0 && _column == 0 && Joins(slice, waiting)) return;

            Put(slice, _areas[_column].X + slice.X, _y + before);
            _y += before + slice.Height + slice.After;

            if (slice.BreakAfter == OdtBreak.Page) NextPage();
            else if (slice.BreakAfter == OdtBreak.Column) NextArea();
        }

        /// <summary>
        /// Says how the page just begun starts, <paramref name="slice"/> first on it and <paramref name="waiting"/> after — and, where it starts clean
        /// with a block the edit left as it was, on the number and master page a kept page started on, the same way, with the same endnotes gathered
        /// before it, takes that kept page and every page after it, as they were, in its place: nothing after it can come out otherwise.
        /// </summary>
        private bool Joins(OdtSlice slice, LinkedList<OdtSlice> waiting)
        {
            _page.Start = Clean(slice, waiting);

            if (_page.Start is not { } start || start.Block <= _changedTo || _untouched < 0 || KeptStart(start) is not { } index) return false;

            var page = kept!.Pages[index];
            if (page.Number != _page.Number || page.Master != _page.Master || page.First != _page.First) return false;

            // The endnotes gathered up to the end of this block, the same as the kept filling gathered — else its last pages say otherwise.
            var block = start.Block - _along;
            var gathered = block + 1 < kept.Blocks.Count ? kept.EndnotesBefore[block + 1] : kept.Endnotes.Count;
            if (gathered != builder._endnotes.Count) return false;

            for (var at = 0; at < gathered; at++)
                if (!ReferenceEquals(builder._endnotes[at].Original, kept.Endnotes[at].Note.Original)) return false;

            _pages.RemoveAt(_pages.Count - 1);
            var shift = _pages.Count - index;

            for (var at = index; at < kept.Pages.Count; at++) _pages.Add(kept.Pages[at].ForReading(_blocks, _along, _by));
            _page = _pages[^1];

            for (var at = start.Block; at < _blocks.Count; at++)
            {
                var was = at - _along;
                _lastPage[at] = kept.LastPage[was] < 0 ? -1 : kept.LastPage[was] + shift;
                if (at > start.Block) (_endnotesBefore[at], _width[at], _noteWidth[at]) = (kept.EndnotesBefore[was], kept.Width[was], kept.NoteWidth[was]);
            }

            _joined = index;
            return true;
        }

        /// <summary>
        /// How a page starts with <paramref name="slice"/>, <paramref name="waiting"/> after it: the block being handed to the pages and which of its
        /// slices, where the rest of that block's slices are all that waits — or null where anything else is carried onto the page.
        /// </summary>
        private (int Block, int Slice)? Clean(OdtSlice slice, LinkedList<OdtSlice> waiting)
        {
            if (slice.PlacedFor != _ordinal || _ordinal < 0) return null;

            var index = _current.IndexOf(slice);
            if (index < 0 || waiting.Count != _current.Count - index - 1) return null;

            var at = index + 1;
            foreach (var next in waiting)
                if (!ReferenceEquals(next, _current[at++])) return null;

            return (_ordinal, index);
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
                again.PlacedFor = next.PlacedFor;
                waiting.AddFirst(again);
            }
        }

        private void Put(OdtSlice slice, double x, double y)
        {
            _page.Placed.Add((slice, x, y));
            _inColumn.Add(_page.Placed.Count - 1);

            if (slice.PlacedFor >= 0) _lastPage[slice.PlacedFor] = _pages.Count - 1;
            if (slice.PlacedFor < 0 || !slice.OfKeptBlock) _page.WholeKept = false;

            if (slice.Notes is { } notes)
                foreach (var note in notes)
                {
                    note.PlacedFor = slice.PlacedFor;
                    _page.Notes.Add(note);
                }

            if (slice.Floats is { } floats)
                foreach (var drift in floats)
                {
                    _anchored |= drift.Page is not null;
                    _page.Floats.Add(drift.OnPage ? drift with { PlacedFor = slice.PlacedFor }
                        : drift.Margin ? drift with { X = (_page.Look.Width * builder.K) + PageMargin, Y = drift.Y + y, PlacedFor = slice.PlacedFor }
                        : drift with { X = drift.X + x, Y = drift.Y + y, PlacedFor = slice.PlacedFor });
                }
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
                        next.PlacedFor = slice.PlacedFor;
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

    /// <summary>
    /// What a filling of the pages turns on besides the text's blocks — how big a point is laid, whether it is only read, the sheet, the document's
    /// settings, the pictures and changes it finds, the style and the medium — compared by value: a filling kept is gone on from only where these are
    /// what they were.
    /// </summary>
    private sealed record FillingBasis(double K, bool ReadOnly, OdtStyleSheet Sheet, OdtSettings Settings, OdtKeptEntries<LayoutPicture> Pictures,
                                       OdtKeptEntries<OdtChange> Changes, LayoutStyle Style, ILayoutMedium Medium);

    /// <summary>
    /// One filling of a document's pages, kept with the document for the next (<see cref="StageMemory"/>): the pages, the blocks of the text they
    /// were filled from, and for each block the page its last slice stands on, how many endnotes were gathered before it and the room it and its
    /// notes were laid in — so the next filling goes on from the first page an edit can reach.
    /// </summary>
    private sealed class KeptFilling
    {
        public required List<OdtPage> Pages { get; init; }

        public required OdtBlocks Blocks { get; init; }

        public required int[] LastPage { get; init; }

        public required int[] EndnotesBefore { get; init; }

        public required double[] Width { get; init; }

        public required double[] NoteWidth { get; init; }

        /// <summary>The endnotes the text's blocks gathered, in order, each with the block that cited it.</summary>
        public required List<(OdtSlice Note, int Block)> Endnotes { get; init; }

        public required FillingBasis Basis { get; init; }

        /// <summary>
        /// Whether a later filling may go on from it: nothing in it said something was wrong, no frame was anchored to a page by its number, and
        /// every endnote is of a block kept from one laying to the next.
        /// </summary>
        public required bool Settled { get; init; }

        /// <summary>
        /// The first block no page was filled with, where the filling stopped once its pages passed what the reader reaches — or null where every
        /// block is on a page. A filling reaching further goes on from its last pages.
        /// </summary>
        public required int? Stopped { get; init; }

        /// <summary>Whether it handed what it says of its blocks to a filling that followed it (<see cref="Handed"/>): no filling goes on from it after.</summary>
        public bool Spent => Volatile.Read(ref _spent) != 0;

        private int _spent;

        /// <summary>
        /// What it says of each of its blocks — the page its last slice stands on, the endnotes gathered before it, the room it and its notes were laid
        /// in — handed to the filling that follows it, to be written over where that filling lays its blocks; null where it handed them already. It is
        /// spent once it has: what it said is no longer its own.
        /// </summary>
        public (int[] LastPage, int[] EndnotesBefore, double[] Width, double[] NoteWidth)? Handed() =>
            Interlocked.Exchange(ref _spent, 1) == 0 ? (LastPage, EndnotesBefore, Width, NoteWidth) : null;
    }

    // ── Headers and footers ─────────────────────────────────────────────────

    private readonly Dictionary<(OdtMasterPage, bool Header, bool First, bool Left), double> _regionHeights = [];

    /// <summary>
    /// How tall a page's header or footer stands, with the room between it and the body — laid once for each master page, and kept from one laying
    /// to the next while what laying it turns on is what it was (<see cref="KeptRegions"/>).
    /// </summary>
    private double RegionHeight(OdtPage page, bool header)
    {
        if (page.Master is not { } master) return 0;

        var key = (master, header, page.First, page.Left);
        if (_regionHeights.TryGetValue(key, out var known)) return known;

        if (RegionPart(master, page, header) is not { } part) return _regionHeights[key] = 0;

        // A master page's header is shown whether or not its page's layout says how it is set.
        var region = (header ? page.Look.Header : page.Look.Footer) ?? OdtRegionLook.Bare;
        var width = RegionWidth(page, region);
        var basis = LayingAt(width, _noteWidth);

        if (Regions?.Height(part.Node, page.First, page.Left, basis) is { } kept) return _regionHeights[key] = kept;

        _fields = (page.Number, Math.Max(page.Number, 1));
        var laid = Blocks(part, width).Sum(slice => slice.Before + slice.Height + slice.After);
        _fields = null;

        var height = region.Height is { } exact ? exact * K : Math.Max(region.MinHeight * K, laid + (region.Box.Down * K));
        Regions?.KeepHeight(part.Node, page.First, page.Left, basis, height + (region.Spacing * K));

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
    /// none of its lines is set. What was laid is said as the stretches of source its pages were drawn from. The blocks no page was filled with
    /// leave room for the pages they would come to (<see cref="PagesUnfilled"/>), and are counted among the document's pages.
    /// </summary>
    private Laid Emit(List<OdtPage> pages)
    {
        var asked = ReaderReach;
        var placed = asked is null ? null : Placed(pages, asked);
        var stretches = new List<(int Start, int End)>();

        // Where each page stands, whether the reader reaches it — only a page they reach is set — and how wide and tall the pages come to.
        var (tops, laid) = (new double[pages.Count], new bool[pages.Count]);
        var (wide, tall) = (0.0, 0.0);
        for (var index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            var paper = new LayoutRect(0, 0, page.Look.Width * K, page.Look.Height * K);
            var top = tall + PageMargin;

            (tops[index], laid[index]) = (top, asked is null || (top < asked.Bottom && top + paper.Height > asked.Top) || placed!.ContainsKey(index));

            var beside = laid[index] ? page.Floats.Where(drift => drift.Margin).Select(drift => drift.X + drift.Width).DefaultIfEmpty(paper.Width).Max() : paper.Width;
            wide = Math.Max(wide, Math.Max(paper.Width, beside) + (2 * PageMargin));
            tall += paper.Height + (2 * PageMargin);
        }

        var unfilled = PagesUnfilled(pages);
        if (unfilled > 0) tall += unfilled * PageTall(pages[^1]);

        var count = pages.Count + unfilled;

        var into = new LayoutBuilder(Medium, (pages.Count / PageRuns.RunLength) + 2);
        into.Open(OdtPieceKinds.Pages, Reading.Root, stops: LayoutStops.None);

        // A run of pages the reader reaches none of is the run put down before, mounted again (PageRuns).
        if (Memory?.Recalled<PageRuns>(typeof(PageRuns)) is not { } runs)
        {
            runs = new PageRuns();
            Memory?.Keep(typeof(PageRuns), runs);
        }

        // A page stands as the page it was filled as: one the reader reaches none of draws only its paper, which a later reading's view of it draws the same.
        runs.PutDown(into, Medium, pages.Count, index => new PageRuns.Standing(pages[index].Filled, tops[index], laid[index], Pieces(pages[index], laid[index])), null,
                     (build, index, top) => this.PageSet(build, pages, count, index, top, laid[index], placed, asked, stretches));

        into.Close();

        return new Laid(into.Seal(), Math.Max(wide, 1), Math.Max(tall, 1), _trouble)
        {
            Reached = asked is null ? null : new LayoutReached(asked.Top, asked.Bottom, Merged(stretches)),
        };
    }

    /// <summary>How tall <paramref name="page"/> stands put down among the pages: its paper and the margin above and below it.</summary>
    private double PageTall(OdtPage page) => (page.Look.Height * K) + (2 * PageMargin);

    /// <summary>
    /// About how many pages the blocks no page was filled with come to, where the filling stopped short of the text's end: the characters read from the
    /// last page's first block on, at as many characters a page as the whole pages before it hold, less the last page itself — none where every block
    /// read is on a page.
    /// </summary>
    private int PagesUnfilled(List<OdtPage> pages)
    {
        if (_pagesFilled is not { Stopped: { } stopped } filled || pages.Count == 0 || TextPart() is not { } text) return 0;

        var blocks = filled.Blocks;
        var first = blocks[0].Start;

        // The last page is filled only as far as the filling went, so the whole pages before it say how much a page holds.
        var (whole, from) = (pages.Count - 1, first);
        if (whole > 0 && FirstBlockOn(pages[^1]) is { } opening) from = blocks[opening].Start;
        if (from <= first) (whole, from) = (pages.Count, blocks[stopped].Start);

        var perPage = Math.Max(from - first, 1) / (double)whole;

    // Only what is read: what a reading that stopped has not read yet is the engine's to leave room for.
        var end = text.End;
        if (text.Node.Children is { Count: > 0 } held && held[^1].Kind == Kinds.Unreached) end = text.ChildAt(held.Count - 1).Start;

        return Math.Max((int)Math.Ceiling((end - from) / perPage) - (pages.Count - whole), 0);

        static int? FirstBlockOn(OdtPage page)
        {
            foreach (var (slice, _, _) in page.Placed)
                if (slice.PlacedFor >= 0) return slice.PlacedFor;

            return null;
        }
    }

    /// <summary>
    /// The page at <paramref name="index"/> of <paramref name="pages"/> set into <paramref name="into"/>, its top <paramref name="top"/> down: its paper, and
    /// — where the reader reaches it (<paramref name="laid"/>) — everything on it, the stretch of the reading it shows said in <paramref name="stretches"/>.
    /// Its header, footer and text say <paramref name="count"/> pages to the document.
    /// </summary>
    private void PageSet(LayoutBuilder into, List<OdtPage> pages, int count, int index, double top, bool laid, Dictionary<int, List<int>>? placed, LayoutReach? asked,
                         List<(int Start, int End)> stretches)
    {
        var page = pages[index];
        var paper = new LayoutRect(0, 0, page.Look.Width * K, page.Look.Height * K);

        into.Open(OdtPieceKinds.Page, at: new LayoutPoint(PageMargin, top), stops: LayoutStops.None);
        into.PageOn(paper);

        Papered(into, page, paper);

        if (laid)
        {
            // A page taken from an earlier filling holds slices that may have let go of their measuring since: its blocks recalled lay them again.
            if (!page.FilledHere)
                foreach (var block in page.BlocksOn()) Rearmed(block);

            foreach (var drift in page.Floats.Where(drift => drift.Behind)) page.PutDown(drift, into);

            Region(into, page, count, header: true);

            // The body and its notes are laid knowing the page they stand on, for the page numbers written in them.
            _fields = (page.Number, count);

            into.Open(OdtPieceKinds.Body, stops: LayoutStops.None);
            foreach (var (slice, x, y) in page.Placed) page.PutDown(slice, into, new LayoutPoint(x, y));
            Separated(into, page);
            into.Close();

            Noted(into, page);
            _fields = null;
            Region(into, page, count, header: false);

            foreach (var drift in page.Floats.Where(drift => !drift.Behind)) page.PutDown(drift, into);

            if (asked is not null && Stretch(page, placed!.GetValueOrDefault(index)) is { } stretch) stretches.Add(stretch);
        }
        else
        {
            into.Covers(paper);
        }

        into.Close();
    }

    /// <summary>About how many pieces setting <paramref name="page"/> puts down: its paper, and — set — what stands on it.</summary>
    private static int Pieces(OdtPage page, bool laid) => laid ? 16 + (2 * page.Placed.Count) + page.Floats.Count : 3;

    /// <summary>
    /// Which page each place the host names stands on, with the places it holds: the page drawn from the stretch of source the place is in —
    /// or, for a place between what any page draws, the first page drawn from past it, else the last.
    /// </summary>
    private static Dictionary<int, List<int>> Placed(List<OdtPage> pages, LayoutReach asked)
    {
        var placed = new Dictionary<int, List<int>>();

        foreach (var place in asked.Places)
        {
            var on = PageReaching(pages, place);

            if (on < 0) continue;
            if (!placed.TryGetValue(on, out var held)) placed[on] = held = [];
            held.Add(place);
        }

        return placed;
    }

    /// <summary>
    /// The first of <paramref name="pages"/> whose slices reach <paramref name="place"/> or past it — the last page where none does, -1 where there are
    /// none — found by halves: the body's slices are placed in the order they are written, so where each page's stretch ends only grows from one page
    /// to the next, and a page standing for no source ends where the nearest before it that does ends.
    /// </summary>
    private static int PageReaching(List<OdtPage> pages, int place)
    {
        var (low, high) = (0, pages.Count);

        while (low < high)
        {
            var middle = (low + high) >>> 1;
            if (EndsBefore(middle)) low = middle + 1;
            else high = middle;
        }

        return low < pages.Count ? low : pages.Count - 1;

        bool EndsBefore(int index)
        {
            for (var at = index; at >= 0; at--)
                if (Stretch(pages[at], null) is { } stretch) return stretch.End < place;

            return true;
        }
    }

    /// <summary>The stretch of source a page's body is drawn from, reaching the places laid with it — or null for a page drawn from none.</summary>
    private static (int Start, int End)? Stretch(OdtPage page, List<int>? places)
    {
        int? start = null, end = null;

        foreach (var (slice, _, _) in page.Placed)
            if (page.SourceOf(slice) is { } source)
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

    /// <summary>Each size of paper a laying sets pages on, washed and edged — made once, since a document's pages are mostly the one size.</summary>
    private readonly Dictionary<LayoutRect, (WashMark Wash, GeometryMark Edge)> _papers = [];

    /// <summary>The page's paper: its colour or white, a faint edge round it, and what its layout washes and rules inside its margins.</summary>
    private void Papered(LayoutBuilder into, OdtPage page, LayoutRect paper)
    {
        var box = page.Look.Box;

        if (!_papers.TryGetValue(paper, out var sheet)) _papers[paper] = sheet = (new WashMark(paper, Ink(Paper)), new GeometryMark(Medium.Rectangle(paper), null, Medium.Stroke(Ink(0x40000000), 1)));

        into.Draw(sheet.Wash);
        into.Draw(sheet.Edge);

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
        var slices = RegionSlices(part, width, page.Number, count);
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
            slice.PutDown(into, new LayoutPoint(inset + slice.X, y));
            y += slice.Height + slice.After;
        }

        into.Close();
    }

    /// <summary>
    /// The slices the header or footer <paramref name="part"/> is laid as <paramref name="width"/> wide on page <paramref name="number"/> of
    /// <paramref name="count"/>: the same slices the last laying that laid it so laid, standing where it now stands — the styles a keystroke in the
    /// body never reaches — and laid afresh, and kept for the next, otherwise. A region whose laying said something was wrong, or gathered an endnote,
    /// is laid every time.
    /// </summary>
    private List<OdtSlice> RegionSlices(ContentPart part, double width, int number, int count)
    {
        var basis = LayingAt(width, _noteWidth);
        if (Regions?.Recalled(part, number, count, basis) is { } kept) return kept;

        var (trouble, endnotes) = (_trouble.Count, _endnotes.Count);
        var slices = Blocks(part, width);

        if (Regions is { } regions && _trouble.Count == trouble && _endnotes.Count == endnotes)
        {
            foreach (var slice in slices) slice.Kept(part);
            regions.Keep(part, number, count, basis, slices);
        }

        return slices;
    }

    /// <summary>The headers and footers this document's layings laid, kept from one to the next — or null where nothing keeps the document's laying.</summary>
    private KeptRegions? Regions
    {
        get
        {
            if (_regions is not null || Memory is not { } memory) return _regions;
            if (memory.Recalled<KeptRegions>(typeof(KeptRegions)) is not { } kept) memory.Keep(typeof(KeptRegions), kept = new KeptRegions());

            return _regions = kept;
        }
    }

    private KeptRegions? _regions;

    /// <summary>
    /// The headers and footers a document's layings laid, kept from one laying to the next by what each is laid from — the region of a master page,
    /// the number and count of the page it stands on, which its fields say, and what laying it turns on — so a keystroke in the body lays no page's
    /// header or footer again; and how tall each region stands.
    ///
    /// <para>
    /// <strong>Kept while used.</strong> What a laying puts down is kept for the next; what the laying after that puts down none of is let go
    /// (<see cref="Aged"/>) — so it holds the regions of the pages the last two layings showed, not one for every page of a long document.
    /// </para>
    /// </summary>
    private sealed class KeptRegions
    {
        private Dictionary<(ContentNode Region, int Number, int Count), (Laying Basis, ContentPart Part, List<OdtSlice> Slices)> _now = [];
        private Dictionary<(ContentNode Region, int Number, int Count), (Laying Basis, ContentPart Part, List<OdtSlice> Slices)> _before = [];
        private readonly Dictionary<(ContentNode Region, bool First, bool Left), (Laying Basis, double Height)> _heights = [];
        private readonly Lock _gate = new();

        /// <summary>
        /// The slices <paramref name="part"/> was laid as on page <paramref name="number"/> of <paramref name="count"/> with <paramref name="basis"/>,
        /// copied to stand where <paramref name="part"/> now stands — or null where none were kept.
        /// </summary>
        public List<OdtSlice>? Recalled(ContentPart part, int number, int count, Laying basis)
        {
            var key = (part.Node, number, count);

            lock (_gate)
            {
                if (!_now.TryGetValue(key, out var kept))
                {
                    if (!_before.Remove(key, out kept)) return null;
                    _now[key] = kept;
                }

                if (!kept.Basis.Equals(basis)) return null;

                var move = ReferenceEquals(kept.Part, part) ? null : new OdtMove(kept.Part, part);
                return kept.Slices.ConvertAll(slice => slice.MovedTo(move));
            }
        }

        /// <summary>Keeps <paramref name="slices"/> as what <paramref name="part"/> was laid as on page <paramref name="number"/> of <paramref name="count"/> with <paramref name="basis"/>.</summary>
        public void Keep(ContentPart part, int number, int count, Laying basis, List<OdtSlice> slices)
        {
            lock (_gate) _now[(part.Node, number, count)] = (basis, part, slices);
        }

        /// <summary>How tall <paramref name="region"/> stood on a first or left page like it with <paramref name="basis"/>, or null where that is not known.</summary>
        public double? Height(ContentNode region, bool first, bool left, Laying basis)
        {
            lock (_gate) return _heights.TryGetValue((region, first, left), out var kept) && kept.Basis.Equals(basis) ? kept.Height : null;
        }

        public void KeepHeight(ContentNode region, bool first, bool left, Laying basis, double height)
        {
            lock (_gate) _heights[(region, first, left)] = (basis, height);
        }

        /// <summary>Says a laying is done: what it put down kept for the next, and what neither it nor the one before put down let go.</summary>
        public void Aged()
        {
            lock (_gate)
            {
                (_before, _now) = (_now, _before);
                _now.Clear();
            }
        }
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
            page.PutDown(note, into, new LayoutPoint(note.X, y));
            y += note.Height;
        }

        into.Close();
    }
}
