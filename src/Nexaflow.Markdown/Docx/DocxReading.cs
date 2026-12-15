using System.Runtime.InteropServices;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// One reading of a package held as text (<see cref="DocxParser"/>): its parts, and the markup of each — one pass left to right, a stack of
/// the elements still open. Every leaf is a copy of what it stands for, at the offset it was read from.
/// </summary>
internal sealed class DocxReading
{
    private string _source;
    private int _end;
    private int _at;

    /// <summary>
    /// How many characters of the main document's body's blocks to read before stopping before the next — or null for a reading of all it is handed.
    /// What is not read then stands as one leaf of the package's characters, held where they are (<see cref="_whole"/>), and the body's own section
    /// and end are read where they stand, at the package's end.
    /// </summary>
    private int? _stopAfter;

    /// <summary>Where the body's blocks began, in the package's characters, once the reading came to them.</summary>
    private int? _blocksFrom;

    /// <summary>Where the reading stopped, in the package's characters, short of the end of the body's blocks.</summary>
    private int? _stoppedAt;

    /// <summary>The package's characters, and where in them the first character this reading reads stands — for what a reading that stops leaves unread.</summary>
    private IContentCharacters? _whole;
    private int _wholeFrom;

    /// <summary>How long a stretch past the characters to read is handed to a reading that stops, so the block it stops after is read whole.</summary>
    private const int Slack = 4096;

    public DocxReading(string source) : this(source, 0, source.Length) { }

    /// <summary>
    /// A reading of <paramref name="source"/> from <paramref name="from"/> up to <paramref name="to"/>, which stand where parts do — or, for an
    /// element read again on its own, where it does: inside <paramref name="depth"/> elements of its part, in the origin starting at
    /// <paramref name="frame"/>, held by the element named <paramref name="holder"/>.
    /// </summary>
    public DocxReading(string source, int from, int to, int depth = 0, int frame = 0, string? holder = null)
    {
        _source = source;
        _at = from;
        _end = to;
        _depth = depth;
        _base = frame;
        _holder = holder;
    }

    /// <summary>How many elements of its part stand open round what this reading reads — none, reading whole parts.</summary>
    private readonly int _depth;

    /// <summary>Where the origin what is being read counts from starts: the block it is in, or where the package starts.</summary>
    private int _base;

    /// <summary>The name of the element holding what this reading reads, for an element read again on its own — what says whether it is a block.</summary>
    private readonly string? _holder;

    /// <summary>The whole source, as a package.</summary>
    public BlockNode Package() => new(DocxParser.Language, Parts(first: true), DocxKinds.Package, offset: 0);

    /// <summary>
    /// The parts from where this reading starts to where it ends — <paramref name="first"/> where that is the start of the text, whose first
    /// part's line has no line end before it. Whatever stands before the first line naming a part is held as written, saying why.
    /// </summary>
    public List<ContentNode> Parts(bool first)
    {
        var parts = new List<ContentNode>();

        var header = NextHeader(_at, first);
        if (header != _at)
        {
            var stray = (header < 0 ? _end : header) - _at;
            parts.Add(ContentNode.Leaf(Kinds.Verbatim, _source.Substring(_at, stray), Roles.Trivia, DocxSays.BeforeFirstPart, At(_at)));
            _at += stray;
        }

        // A part is an origin following the part before it: what it holds counts from where it starts, so a change in one part moves every part
        // after it along without making any of them again — each the very part it was.
        var frame = _base;

        while (_at < _end)
        {
            var start = _at;
            _base = start;

            var opening = Header(first && start == 0);
            var next = NextHeader(_at, false);
            var contentEnd = next < 0 ? _end : next;

            var children = new List<ContentNode>(4) { opening };
            Markup(contentEnd, children);
            parts.Add(ContentNode.OriginBranch(DocxKinds.Part, children));
            _base = frame;
        }

        return parts;
    }

    /// <summary>
    /// The one element this reading's stretch holds, read on its own — or null where the stretch is not one whole element that reads with
    /// nothing wrong in it. An element whose tags all balance and say nothing wrong reads the same alone as among what stands round it, since
    /// the reading of a part closes what it opened in the order it opened it; one that does not could read otherwise there.
    /// </summary>
    public ContentNode? Element()
    {
        var read = new List<ContentNode>(1);
        Markup(_end, read);
        return read is [{ Kind: DocxKinds.Element } element] && !element.SelfAndDescendants().Any(node => node.Trouble is not null) ? element : null;
    }

    /// <summary>
    /// What this reading's stretch holds, read on its own as a run of what the element named by its holder holds — elements, characters,
    /// references — or null where it does not read with nothing wrong in it: an end tag closing nothing in it, an element it opens left open.
    /// A run that balances and says nothing wrong reads the same alone as among what stands round it, as one element does (<see cref="Element"/>).
    /// </summary>
    public List<ContentNode>? Content()
    {
        var read = new List<ContentNode>();
        Markup(_end, read);

        foreach (var node in read)
            if (node.SelfAndDescendants().Any(inner => inner.Trouble is not null)) return null;

        return read;
    }

    /// <summary>Where the line naming the next part starts at or after <paramref name="from"/> — its line end before it — or -1.</summary>
    private int NextHeader(int from, bool first)
    {
        if (first && from == 0 && Opens(0)) return 0;

        for (var at = _source.IndexOf('\n', from); at >= 0 && at < _end; at = _source.IndexOf('\n', at + 1))
            if (Opens(at + 1)) return at;

        return -1;
    }

    private bool Opens(int at) => at + DocxPackageText.Opening.Length <= _end
                                  && string.CompareOrdinal(_source, at, DocxPackageText.Opening, 0, DocxPackageText.Opening.Length) == 0;

    /// <summary>The line naming a part: its line end before it, the opening, the name, what it says of its bytes, the close and its line end.</summary>
    private ContentNode Header(bool first)
    {
        var start = _at;
        var parts = new List<ContentNode>(6);

        var opening = (first ? 0 : 1) + DocxPackageText.Opening.Length;
        parts.Add(ContentNode.Leaf(Kinds.Token, _source.Substring(_at, opening), Roles.Open, offset: At(_at)));
        _at += opening;

        var lineEnd = _source.IndexOf('\n', _at);
        if (lineEnd < 0 || lineEnd > _end) lineEnd = _end;

        var close = _source.IndexOf(DocxPackageText.Closing, _at, lineEnd - _at, StringComparison.Ordinal);
        if (close < 0)
        {
            // A line that never closes names nothing: held as written, and the part read on from the next line.
            parts.Add(ContentNode.Leaf(Kinds.Verbatim, _source.Substring(_at, lineEnd - _at), Roles.Name, DocxSays.HeaderNotClosed, At(_at)));
            _at = lineEnd;
        }
        else
        {
            var name = _at;
            while (name < close && _source[name] != ' ') name++;
            parts.Add(ContentNode.Leaf(DocxKinds.PartName, _source.Substring(_at, name - _at), Roles.Name, offset: At(_at)));
            _at = name;

            if (_at < close)
            {
                parts.Add(ContentNode.Leaf(DocxKinds.PartFlags, _source.Substring(_at, close - _at), Roles.Trivia, offset: At(_at)));
                _at = close;
            }

            parts.Add(ContentNode.Leaf(Kinds.Token, DocxPackageText.Closing, Roles.Close, offset: At(_at)));
            _at += DocxPackageText.Closing.Length;
        }

        if (_at < _end && _source[_at] == '\n')
        {
            parts.Add(ContentNode.Leaf(Kinds.Space, "\n", Roles.Trivia, offset: At(_at)));
            _at++;
        }

        return ContentNode.Branch(DocxKinds.PartHeader, parts, Roles.Name, At(start));
    }

    // ── Markup ──────────────────────────────────────────────────────────────

    /// <summary>
    /// An element still open: where it started and where that stands in the origin holding it, its start tag's name, what it holds so far — and, for a
    /// block, the start of the origin holding it, which what follows the block counts from again.
    /// </summary>
    private sealed class Open(int start, string name, ContentNode tag, int? frame, int offset)
    {
        public int Start { get; } = start;

        public string Name { get; } = name;

        public List<ContentNode> Children { get; } = [tag];

        /// <summary>Where the origin holding it starts, for a block — which is an origin itself — or null for any other element.</summary>
        public int? Frame { get; } = frame;

        /// <summary>Where it started, counted from the origin holding it — said when it opened, so a reading that stops and reads on at the body's end still says it.</summary>
        public int Offset { get; } = offset;
    }

    /// <summary>
    /// <paramref name="element"/>, open until now, as one piece: a block an origin following the piece before it, what follows it counting
    /// from where the origin holding it does again; any other element standing where it started.
    /// </summary>
    private ContentNode Closed(Open element)
    {
        if (element.Frame is not { } frame) return ContentNode.Branch(DocxKinds.Element, element.Children, Roles.Element, element.Offset);

        _base = frame;
        return ContentNode.OriginBranch(DocxKinds.Element, element.Children);
    }

    /// <summary>How deep inside a part's root element a body's blocks stand: the root holds the body, which holds them.</summary>
    private const int BlockDepth = 2;

    /// <summary>
    /// Whether an element named <paramref name="name"/>, held by one named <paramref name="holder"/>, is a block counted from where it starts: a
    /// table's row, or a paragraph or a table standing in a table's cell or in a content control's content.
    /// </summary>
    private static bool Originates(string name, string? holder)
    {
        if (holder is null) return false;

    var local = Local(name);
        var held = Local(holder);
        return (local.SequenceEqual("tr") && held.SequenceEqual("tbl"))
               || ((local.SequenceEqual("p") || local.SequenceEqual("tbl")) && (held.SequenceEqual("tc") || held.SequenceEqual("sdtContent")));
    }

    /// <summary>A name as written, without its prefix.</summary>
    private static ReadOnlySpan<char> Local(string name) => name.AsSpan(name.IndexOf(':') + 1);

    /// <summary>
    /// Where <paramref name="position"/> in the source stands counting from the origin it is read in — the block it is in, or where the
    /// package starts.
    /// </summary>
    private int At(int position) => position - _base;

    /// <summary>The markup of a part, up to <paramref name="end"/>, into <paramref name="into"/>.</summary>
    private void Markup(int end, List<ContentNode> into)
    {
        var open = new List<Open>();

        List<ContentNode> Into() => open.Count > 0 ? open[^1].Children : into;

        while (_at < end)
        {
            var c = _source[_at];

            // A reading that stops stops before a block of the main document's body once it has read enough of them.
            if (c == '<' && _stopAfter is { } after && this.AmongTheBodysBlocks(open) && !Ahead("</", end))
            {
                _blocksFrom ??= _wholeFrom + _at;
                if (_wholeFrom + _at - _blocksFrom.Value >= after && this.Stopped(open, Into()))
                {
                    end = _end;
                    continue;
                }
            }

            // Characters stand inside an element where one is open — or, for what one element holds read on its own, inside that element.
            if (c == '<') Tag(end, open, Into);
            else if (c == '&') Reference(end, Into(), open.Count > 0 || _holder is not null);
            else Characters(end, Into(), open.Count > 0 || _holder is not null, follows: _depth + open.Count == BlockDepth);
        }

        // What is still open at the end of the part ends there, saying it was never closed.
        while (open.Count > 0)
        {
            var element = open[^1];
            open.RemoveAt(open.Count - 1);
            var node = this.Closed(element).Saying(DocxSays.NeverClosed);
            Into().Add(node);
        }
    }

    /// <summary>
    /// Whether what is read now stands among the blocks of the main document's body: two inside a part's <c>w:document</c>, in its <c>w:body</c> — or, read
    /// on from where a reading stopped, as deep as those are.
    /// </summary>
    private bool AmongTheBodysBlocks(List<Open> open) =>
        _depth == BlockDepth ? open.Count == 0
        : _depth == 0 && open.Count == BlockDepth && Local(open[0].Name).SequenceEqual("document") && Local(open[1].Name).SequenceEqual("body");

    /// <summary>
    /// Stops the reading here, before a block of the body: read on, the rest of the stretch is left as it stood; read from the start, what is not read —
    /// up to the body's own section, found from the package's end (<see cref="TailFrom"/>) — added to <paramref name="into"/> as one leaf of the package's
    /// characters where they are, and the reading carried on at that section, so the body's section, its end and the document's are read as written. False,
    /// and the reading goes on to the end, where no such end can be found past here.
    /// </summary>
    private bool Stopped(List<Open> open, List<ContentNode> into)
    {
        var here = _wholeFrom + _at;

        if (_depth == BlockDepth)
        {
            _stoppedAt = here;
            _at = _end;
            return true;
        }

        if (this.TailFrom(open[1].Name, here) is not { } tail || tail <= here)
        {
            _stopAfter = null;
            return false;
        }

        into.Add(ContentNode.Leaf(Kinds.Unreached, _whole!, here, tail - here, Roles.Trivia, At(_at)));
        _stoppedAt = here;
        _stopAfter = null;

        // What is read from here on is the package's characters from the body's section: every place counted as it stands among them.
        _base -= tail - _wholeFrom;
        _source = _whole!.Slice(tail, _whole.Length - tail);
        (_at, _end, _wholeFrom) = (0, _source.Length, tail);
        return true;
    }

    /// <summary>
    /// Where the main document's body's tail starts in the package's characters — its own section, where one is the last thing it holds, or its end tag —
    /// found from the package's end, past <paramref name="here"/>: the body's end tag, named as <paramref name="body"/> names it, followed by the document's
    /// and nothing else. Null where the package does not end so.
    /// </summary>
    private int? TailFrom(string body, int here)
    {
        var whole = _whole!;
        var prefix = body[..(body.IndexOf(':') + 1)];
        var closing = "</" + body + ">";

        for (var span = 4096L; ; span *= 4)
        {
            var from = (int)Math.Max(here, whole.Length - span);
            var text = whole.Slice(from, whole.Length - from);
            var close = text.LastIndexOf(closing, StringComparison.Ordinal);

            if (close >= 0 && EndsTheDocument(text.AsSpan(close + closing.Length), prefix) && TailIn(text, close, prefix) is >= 0 and var start) return from + start;
            if (from == here) return null;
        }
    }

    /// <summary>Whether <paramref name="after"/>, what follows the body's end tag, is the document's end tag alone, with space round it.</summary>
    private static bool EndsTheDocument(ReadOnlySpan<char> after, string prefix)
    {
        after = after.Trim();
        return after.StartsWith("</") && after[2..].StartsWith(prefix) && after[(2 + prefix.Length)..].SequenceEqual("document>");
    }

    /// <summary>
    /// Where in <paramref name="text"/> the body's tail starts, its end tag standing at <paramref name="close"/>: the start of its own section, where the last
    /// thing before the end tag is one — past every section written inside it, as a change to it holds the one it was — or the end tag; -1 where that
    /// section starts before <paramref name="text"/> does.
    /// </summary>
    private static int TailIn(string text, int close, string prefix)
    {
        var name = prefix + "sectPr";
        var at = close;
        while (at > 0 && char.IsWhiteSpace(text[at - 1])) at--;

        // A section closing itself, or none.
        if (at >= 2 && text[at - 1] == '>' && text[at - 2] == '/')
        {
            var opened = text.LastIndexOf('<', at - 1);
            if (opened < 0) return -1;

            return IsNamed(text, opened + 1, name) ? opened : close;
        }

        if (!text.AsSpan(0, at).EndsWith("</" + name + ">")) return close;

        var depth = 0;
        for (var find = at; find > 0;)
        {
            var found = text.LastIndexOf(name, find - 1, StringComparison.Ordinal);
            if (found < 1) return -1;

            find = found;
            if (!IsNamed(text, found, name)) continue;

            if (found >= 2 && text[found - 1] == '/' && text[found - 2] == '<')
            {
                depth++;
                continue;
            }

            if (text[found - 1] != '<') continue;

            var shut = text.IndexOf('>', found);
            if (shut > 0 && text[shut - 1] == '/') continue;
            if (--depth == 0) return found - 1;
        }

        return -1;
    }

    /// <summary>Whether <paramref name="name"/> is written at <paramref name="at"/> in <paramref name="text"/> as a whole name, not the start of a longer one.</summary>
    private static bool IsNamed(string text, int at, string name) =>
        string.CompareOrdinal(text, at, name, 0, name.Length) == 0 && (at + name.Length >= text.Length || !DocxMarkup.IsNameCharacter(text[at + name.Length]));

    /// <summary>
    /// <paramref name="characters"/> — a package as its text — read from their start, stopping before the first block of the main document's body past
    /// <paramref name="stopAfter"/> characters of its blocks: the tree, standing for every character — what is not read held as one leaf among the body's
    /// blocks, before its own section — and where the reading stopped; or read whole, where it came to the end first. Handed a stretch a little past where it
    /// may stop, and one twice as long while that is not enough, so only what it reads is copied, with the body's end.
    /// </summary>
    public static (BlockNode Tree, int? ReadTo) StoppingInTheBody(IContentCharacters characters, int stopAfter)
    {
        var length = (int)Math.Min(characters.Length, (long)stopAfter + Slack);

        while (true)
        {
            var reading = new DocxReading(characters.Slice(0, length)) { _stopAfter = stopAfter, _whole = characters };
            var tree = reading.Package();

            if (reading._stoppedAt is { } stopped) return (tree, stopped);
            if (length == characters.Length) return (tree, null);

            length = (int)Math.Min(characters.Length, 2L * length);
        }
    }

    /// <summary>
    /// What a reading that stopped has not read (<see cref="Kinds.Unreached"/>): the leaf, where it starts in the package's characters, and the pieces holding
    /// it — the package, its part, the part's document and the document's body — each with where the next stands among its children, the leaf's place last;
    /// or null where everything is read.
    /// </summary>
    internal static (ContentNode Leaf, int Start, (ContentNode Holder, int At)[] Path)? Unread(ContentNode tree)
    {
        var parts = tree.Children;
        var partStart = tree.Width;

        for (var p = parts.Count - 1; p >= 0; p--)
        {
            partStart -= parts[p].Width;
            if (parts[p].Kind != DocxKinds.Part || Named(parts[p], "document") is not { } document || Named(document.Node, "body") is not { } body) continue;

            var blocks = body.Node.Children;
            var after = 0;
            for (var b = blocks.Count - 1; b >= 0 && b >= blocks.Count - 8; b--)
            {
                if (blocks[b].Kind == Kinds.Unreached)
                {
                    var bodyStart = partStart + WidthBefore(parts[p], document.At) + WidthBefore(document.Node, body.At);
                    return (blocks[b], bodyStart + body.Node.Width - after - blocks[b].Width, [(tree, p), (parts[p], document.At), (document.Node, body.At), (body.Node, b)]);
                }

                after += blocks[b].Width;
            }
        }

        return null;

        static (ContentNode Node, int At)? Named(ContentNode holder, string local)
        {
            for (var at = 0; at < holder.Children.Count; at++)
                if (holder.Children[at] is { Kind: DocxKinds.Element, Children: [{ Kind: DocxKinds.Tag } tag, ..] } element && Local(DocxMarkup.NameOf(tag.Text)).SequenceEqual(local))
                    return (element, at);

            return null;
        }

        static int WidthBefore(ContentNode holder, int at)
        {
            var width = 0;
            for (var before = 0; before < at; before++) width += holder.Children[before].Width;

            return width;
        }
    }

    /// <summary>Where a reading that stopped stopped — where what it has not read starts — or null where it read all of it.</summary>
    internal static int? UnreadFrom(ContentNode tree) => Unread(tree)?.Start;

    /// <summary>
    /// <paramref name="before"/> — a reading of <paramref name="characters"/> that stopped at <paramref name="readTo"/> among the body's blocks — read on from
    /// there, stopping again before the first block past <paramref name="stopAfter"/> characters on, or come to the body's own section: the tree, what was added
    /// to it, told down the pieces holding it (<see cref="SyntaxChange"/>), and where it stopped now — null where it read the rest. Null where
    /// <paramref name="before"/> did not stop there, or what it reads on does not end where the blocks do.
    /// </summary>
    public static (ContentNode Tree, SyntaxChange Change, int? ReadTo)? OnFromWhereItStopped(ContentNode before, int readTo, IContentCharacters characters, int stopAfter)
    {
        if (Unread(before) is not { } unread || unread.Start != readTo) return null;

        var path = unread.Path;
        var partStart = 0;
        for (var p = 0; p < path[0].At; p++) partStart += before.Children[p].Width;

        var end = readTo + unread.Leaf.Width;
        var left = end - readTo;
        var length = (int)Math.Min(left, (long)stopAfter + Slack);
        var body = DocxMarkup.NameOf(path[3].Holder.Children[0].Text);

        while (true)
        {
            var reading = new DocxReading(characters.Slice(readTo, length), 0, length, BlockDepth, partStart - readTo, body)
            {
                _stopAfter = stopAfter, _blocksFrom = readTo, _whole = characters, _wholeFrom = readTo,
            };

            var read = new List<ContentNode>();
            reading.Markup(length, read);

            if (reading._stoppedAt is null && length < left)
            {
                length = (int)Math.Min(left, 2L * length);
                continue;
            }

            // Come to the body's own section, the blocks read must end where the body's do: an element left open there reads otherwise read whole.
            if (reading._stoppedAt is null && read.Exists(node => node.Trouble == DocxSays.NeverClosed)) return null;

            if (reading._stoppedAt is { } stopped)
                read.Add(ContentNode.Leaf(Kinds.Unreached, characters, stopped, end - stopped, Roles.Trivia, stopped - partStart));

            // Each piece holding what was not read is the one it was, with what it holds read on.
            var (holder, at) = path[3];
            var tree = holder.With(holder.Children.Spliced(at, 1, CollectionsMarshal.AsSpan(read)));
            List<ChildChange> told = [ChildChange.Spliced(at, 1, read.Count)];

            for (var level = 2; level >= 0; level--)
            {
                (holder, at) = path[level];
                tree = level == 0 ? new BlockNode(DocxParser.Language, holder.Children.Spliced(at, 1, [tree]), DocxKinds.Package, offset: 0) : holder.With(holder.Children.Spliced(at, 1, [tree]));
                told = [ChildChange.Inside(at, told)];
            }

            return (tree, new SyntaxChange(before, told), reading._stoppedAt);
        }
    }

    private void Tag(int end, List<Open> open, Func<List<ContentNode>> into)
    {
        var start = _at;

        if (Ahead("<?", end))
        {
            var close = Find("?>", end);
            var stop = close < 0 ? end : close + 2;
            var text = _source.Substring(start, stop - start);
            var kind = text.StartsWith("<?xml", StringComparison.Ordinal) && (text.Length == 5 || !DocxMarkup.IsNameCharacter(text[5]))
                ? DocxKinds.Declaration
                : DocxKinds.Instruction;
            into().Add(ContentNode.Leaf(kind, text, Roles.Trivia, close < 0 ? DocxSays.NeverClosed : null, At(start)));
            _at = stop;
            return;
        }

        if (Ahead("<!--", end))
        {
            var close = Find("-->", end);
            var stop = close < 0 ? end : close + 3;
            into().Add(ContentNode.Leaf(Kinds.Comment, _source.Substring(start, stop - start), Roles.Trivia, close < 0 ? DocxSays.NeverClosed : null, At(start)));
            _at = stop;
            return;
        }

        if (Ahead("<![CDATA[", end))
        {
            var close = Find("]]>", end);
            var stop = close < 0 ? end : close + 3;
            into().Add(ContentNode.Leaf(DocxKinds.CData, _source.Substring(start, stop - start), Roles.Element, close < 0 ? DocxSays.NeverClosed : null, At(start)));
            _at = stop;
            return;
        }

        if (Ahead("<!", end))
        {
            var close = Find(">", end);
            var stop = close < 0 ? end : close + 1;
            into().Add(ContentNode.Leaf(DocxKinds.Instruction, _source.Substring(start, stop - start), Roles.Trivia, close < 0 ? DocxSays.NeverClosed : null, At(start)));
            _at = stop;
            return;
        }

        var closing = Ahead("</", end);
        var nameStart = start + (closing ? 2 : 1);
        var nameEnd = nameStart;
        while (nameEnd < end && DocxMarkup.IsNameCharacter(_source[nameEnd])) nameEnd++;

        var stopAt = nameEnd > nameStart ? TagEnd(nameEnd, end) : -1;
        if (stopAt < 0)
        {
            // A '<' starting nothing, or a tag running off the end of the part: the '<' held as written, and the reading goes on after it.
            into().Add(ContentNode.Leaf(Kinds.Verbatim, "<", Roles.Element, DocxSays.NotATag, At(start)));
            _at = start + 1;
            return;
        }

        var name = _source.Substring(nameStart, nameEnd - nameStart);
        var tagText = _source.Substring(start, stopAt - start);
        _at = stopAt;

        if (closing)
        {
            var match = open.FindLastIndex(element => element.Name == name);
            if (match < 0)
            {
                into().Add(ContentNode.Leaf(Kinds.Verbatim, tagText, Roles.Element, DocxSays.ClosesNothing, At(start)));
                return;
            }

            // Whatever opened inside it and never closed ends where it does.
            while (open.Count - 1 > match)
            {
                var inner = open[^1];
                open.RemoveAt(open.Count - 1);
                open[^1].Children.Add(this.Closed(inner).Saying(DocxSays.NeverClosed));
            }

            var element = open[^1];
            open.RemoveAt(open.Count - 1);
            element.Children.Add(ContentNode.Leaf(DocxKinds.Tag, tagText, Roles.Close, offset: At(start)));
            into().Add(this.Closed(element));
            return;
            }

            // A block of a body — an element two inside its part's root — is an origin: what is inside it counts from where it starts. So is a
            // table's row, and a block standing in a table's cell or a content control's content, so a table, or a list of contents, is read and
            // kept row by row and block by block.
            var origin = _depth + open.Count == BlockDepth || Originates(name, open.Count > 0 ? open[^1].Name : _holder);
            var frame = _base;
            if (origin) _base = start;

            var tag = ContentNode.Leaf(DocxKinds.Tag, tagText, Roles.Open, offset: At(start));
            if (tagText.EndsWith("/>", StringComparison.Ordinal))
            {
                into().Add(origin ? ContentNode.OriginBranch(DocxKinds.Element, [tag]) : ContentNode.Branch(DocxKinds.Element, [tag], Roles.Element, At(start)));
                _base = frame;
            }
            else open.Add(new Open(start, name, tag, origin ? frame : null, At(start)));
    }

    /// <summary>Where a tag whose name ends at <paramref name="from"/> ends — past its <c>&gt;</c>, quoted values read past — or -1.</summary>
    private int TagEnd(int from, int end)
    {
        char? quote = null;
        for (var at = from; at < end; at++)
        {
            var c = _source[at];
            if (quote is { } q)
            {
                if (c == q) quote = null;
            }
            else if (c is '"' or '\'') quote = c;
            else if (c == '>') return at + 1;
            else if (c == '<') return -1;
        }

        return -1;
    }

    private void Reference(int end, List<ContentNode> into, bool inside)
    {
        var start = _at;
        var stop = start + 1;
        while (stop < end && stop - start < 32 && (DocxMarkup.IsNameCharacter(_source[stop]) || _source[stop] == '#')) stop++;

        if (stop < end && _source[stop] == ';' && stop > start + 1 && DocxMarkup.Decoded(_source.AsSpan(start, stop + 1 - start)) is not null)
        {
            into.Add(ContentNode.Leaf(DocxKinds.Reference, _source.Substring(start, stop + 1 - start), inside ? Roles.Element : Roles.Trivia, offset: At(start)));
            _at = stop + 1;
            return;
        }

        into.Add(ContentNode.Leaf(Kinds.Verbatim, "&", inside ? Roles.Element : Roles.Trivia, DocxSays.NotAReference, At(start)));
        _at = start + 1;
    }

    /// <summary>
    /// Characters up to the next tag or reference: text where they stand <paramref name="inside"/> an element, and outside any either space or what
    /// stands outside every element. What stands among a body's blocks — <paramref name="follows"/> — is an origin as they are, following the piece
    /// before it, so a change moving it along moves the very characters it was.
    /// </summary>
    private void Characters(int end, List<ContentNode> into, bool inside, bool follows)
    {
        var start = _at;
        var stop = start;
        while (stop < end && _source[stop] is not ('<' or '&')) stop++;

        var text = _source.Substring(start, stop - start);
        _at = stop;

        var (kind, role, trouble) = inside ? (DocxKinds.Text, Roles.Element, (string?)null)
                                  : string.IsNullOrWhiteSpace(text) || text == "\uFEFF" ? (Kinds.Space, Roles.Trivia, null)
                                  : (Kinds.Verbatim, Roles.Trivia, DocxSays.OutsideAnyElement);

        into.Add(follows ? ContentNode.OriginLeaf(kind, text, role).Saying(trouble) : ContentNode.Leaf(kind, text, role, trouble, At(start)));
    }

    private bool Ahead(string what, int end) =>
        _at + what.Length <= end && string.CompareOrdinal(_source, _at, what, 0, what.Length) == 0;

    private int Find(string what, int end)
    {
        var found = _source.IndexOf(what, _at, end - _at, StringComparison.Ordinal);
        return found;
    }
}

/// <summary>What a reading says of markup it could not read — the words under a wave.</summary>
internal static class DocxSays
{
    public const string BeforeFirstPart = "Nothing names the part these characters are in.";
    public const string HeaderNotClosed = "This line naming a part is never closed with ?>.";
    public const string NeverClosed = "This is never closed.";
    public const string NotATag = "This < starts no tag.";
    public const string ClosesNothing = "This end tag closes nothing that is open.";
    public const string NotAReference = "This & names no character.";
    public const string OutsideAnyElement = "These characters stand outside any element.";
}
