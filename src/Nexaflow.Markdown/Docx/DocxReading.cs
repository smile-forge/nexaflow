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

    /// <summary>A reading of <paramref name="source"/> from <paramref name="from"/> up to <paramref name="to"/>, which stand where parts do.</summary>
    public DocxReading(string source, int from, int to)
    {
        _source = source;
        _at = from;
        _end = to;
    }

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
            parts.Add(ContentNode.Leaf(Kinds.Verbatim, _source.Substring(_at, stray), Roles.Trivia, DocxSays.BeforeFirstPart, _at));
            _at += stray;
        }

        while (_at < _end)
        {
            var start = _at;
            var opening = Header(first && start == 0);
            var next = NextHeader(_at, false);
            var contentEnd = next < 0 ? _end : next;

            var children = new List<ContentNode>(4) { opening };
            Markup(contentEnd, children);
            parts.Add(ContentNode.Branch(DocxKinds.Part, children, Roles.Element, start));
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
        parts.Add(ContentNode.Leaf(Kinds.Token, _source.Substring(_at, opening), Roles.Open, offset: _at));
        _at += opening;

        var lineEnd = _source.IndexOf('\n', _at);
        if (lineEnd < 0 || lineEnd > _end) lineEnd = _end;

        var close = _source.IndexOf(DocxPackageText.Closing, _at, lineEnd - _at, StringComparison.Ordinal);
        if (close < 0)
        {
            // A line that never closes names nothing: held as written, and the part read on from the next line.
            parts.Add(ContentNode.Leaf(Kinds.Verbatim, _source.Substring(_at, lineEnd - _at), Roles.Name, DocxSays.HeaderNotClosed, _at));
            _at = lineEnd;
        }
        else
        {
            var name = _at;
            while (name < close && _source[name] != ' ') name++;
            parts.Add(ContentNode.Leaf(DocxKinds.PartName, _source.Substring(_at, name - _at), Roles.Name, offset: _at));
            _at = name;

            if (_at < close)
            {
                parts.Add(ContentNode.Leaf(DocxKinds.PartFlags, _source.Substring(_at, close - _at), Roles.Trivia, offset: _at));
                _at = close;
            }

            parts.Add(ContentNode.Leaf(Kinds.Token, DocxPackageText.Closing, Roles.Close, offset: _at));
            _at += DocxPackageText.Closing.Length;
        }

        if (_at < _end && _source[_at] == '\n')
        {
            parts.Add(ContentNode.Leaf(Kinds.Space, "\n", Roles.Trivia, offset: _at));
            _at++;
        }

        return ContentNode.Branch(DocxKinds.PartHeader, parts, Roles.Name, start);
    }

    // ── Markup ──────────────────────────────────────────────────────────────

    /// <summary>An element still open: where it started, its start tag's name and what it holds so far.</summary>
    private sealed class Open(int start, string name, ContentNode tag)
    {
        public int Start { get; } = start;

        public string Name { get; } = name;

        public List<ContentNode> Children { get; } = [tag];
    }

    /// <summary>The markup of a part, up to <paramref name="end"/>, into <paramref name="into"/>.</summary>
    private void Markup(int end, List<ContentNode> into)
    {
        var open = new List<Open>();

        List<ContentNode> Into() => open.Count > 0 ? open[^1].Children : into;

        while (_at < end)
        {
            var c = _source[_at];

            if (c == '<') Tag(end, open, Into);
            else if (c == '&') Reference(end, Into(), open.Count > 0);
            else Characters(end, Into(), open.Count > 0);
        }

        // What is still open at the end of the part ends there, saying it was never closed.
        while (open.Count > 0)
        {
            var element = open[^1];
            open.RemoveAt(open.Count - 1);
            var node = ContentNode.Branch(DocxKinds.Element, element.Children, Roles.Element, element.Start).Saying(DocxSays.NeverClosed);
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
            into().Add(ContentNode.Leaf(kind, text, Roles.Trivia, close < 0 ? DocxSays.NeverClosed : null, start));
            _at = stop;
            return;
        }

        if (Ahead("<!--", end))
        {
            var close = Find("-->", end);
            var stop = close < 0 ? end : close + 3;
            into().Add(ContentNode.Leaf(Kinds.Comment, _source.Substring(start, stop - start), Roles.Trivia, close < 0 ? DocxSays.NeverClosed : null, start));
            _at = stop;
            return;
        }

        if (Ahead("<![CDATA[", end))
        {
            var close = Find("]]>", end);
            var stop = close < 0 ? end : close + 3;
            into().Add(ContentNode.Leaf(DocxKinds.CData, _source.Substring(start, stop - start), Roles.Element, close < 0 ? DocxSays.NeverClosed : null, start));
            _at = stop;
            return;
        }

        if (Ahead("<!", end))
        {
            var close = Find(">", end);
            var stop = close < 0 ? end : close + 1;
            into().Add(ContentNode.Leaf(DocxKinds.Instruction, _source.Substring(start, stop - start), Roles.Trivia, close < 0 ? DocxSays.NeverClosed : null, start));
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
            into().Add(ContentNode.Leaf(Kinds.Verbatim, "<", Roles.Element, DocxSays.NotATag, start));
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
                into().Add(ContentNode.Leaf(Kinds.Verbatim, tagText, Roles.Element, DocxSays.ClosesNothing, start));
                return;
            }

            // Whatever opened inside it and never closed ends where it does.
            while (open.Count - 1 > match)
            {
                var inner = open[^1];
                open.RemoveAt(open.Count - 1);
                open[^1].Children.Add(ContentNode.Branch(DocxKinds.Element, inner.Children, Roles.Element, inner.Start).Saying(DocxSays.NeverClosed));
            }

            var element = open[^1];
            open.RemoveAt(open.Count - 1);
            element.Children.Add(ContentNode.Leaf(DocxKinds.Tag, tagText, Roles.Close, offset: start));
            into().Add(ContentNode.Branch(DocxKinds.Element, element.Children, Roles.Element, element.Start));
            return;
        }

        var tag = ContentNode.Leaf(DocxKinds.Tag, tagText, Roles.Open, offset: start);
        if (tagText.EndsWith("/>", StringComparison.Ordinal)) into().Add(ContentNode.Branch(DocxKinds.Element, [tag], Roles.Element, start));
        else open.Add(new Open(start, name, tag));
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
            into.Add(ContentNode.Leaf(DocxKinds.Reference, _source.Substring(start, stop + 1 - start), inside ? Roles.Element : Roles.Trivia, offset: start));
            _at = stop + 1;
            return;
        }

        into.Add(ContentNode.Leaf(Kinds.Verbatim, "&", inside ? Roles.Element : Roles.Trivia, DocxSays.NotAReference, start));
        _at = start + 1;
    }

    private void Characters(int end, List<ContentNode> into, bool inside)
    {
        var start = _at;
        var stop = start;
        while (stop < end && _source[stop] is not ('<' or '&')) stop++;

        var text = _source.Substring(start, stop - start);
        _at = stop;

        if (inside) into.Add(ContentNode.Leaf(DocxKinds.Text, text, Roles.Element, offset: start));
        else if (string.IsNullOrWhiteSpace(text) || text == "\uFEFF") into.Add(ContentNode.Leaf(Kinds.Space, text, Roles.Trivia, offset: start));
        else into.Add(ContentNode.Leaf(Kinds.Verbatim, text, Roles.Trivia, DocxSays.OutsideAnyElement, start));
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
