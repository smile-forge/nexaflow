using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// One reading of a package held as text (<see cref="DocxParser"/>): its parts, and the markup of each — one pass left to right, a stack of
/// the elements still open. Every leaf is a copy of what it stands for, at the offset it was read from.
/// </summary>
internal sealed class DocxReading
{
    private readonly string _source;
    private readonly int _end;
    private int _at;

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
    /// An element still open: where it started, its start tag's name, what it holds so far — and, for a block, the start of the origin
    /// holding it, which what follows the block counts from again.
    /// </summary>
    private sealed class Open(int start, string name, ContentNode tag, int? frame)
    {
        public int Start { get; } = start;

        public string Name { get; } = name;

        public List<ContentNode> Children { get; } = [tag];

        /// <summary>Where the origin holding it starts, for a block — which is an origin itself — or null for any other element.</summary>
        public int? Frame { get; } = frame;
    }

    /// <summary>
    /// <paramref name="element"/>, open until now, as one piece: a block an origin following the piece before it, what follows it counting
    /// from where the origin holding it does again; any other element standing where it started.
    /// </summary>
    private ContentNode Closed(Open element)
    {
        if (element.Frame is not { } frame) return ContentNode.Branch(DocxKinds.Element, element.Children, Roles.Element, At(element.Start));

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
            else open.Add(new Open(start, name, tag, origin ? frame : null));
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
