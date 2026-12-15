using System.Globalization;

using System.Runtime.InteropServices;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;

namespace Nexaflow.Markdown.Odt;

/// <summary>
/// One reading of one OpenDocument's source: the characters walked once, left to right, each element read with what it holds down to its
/// closing tag. See <see cref="OdtParser"/> for what comes out.
///
/// <para>
/// <strong>Every piece is placed in the order it was read</strong> and says where, so the tree prints back as exactly what was written,
/// malformed or not (R5, R6).
/// </para>
/// <para>
/// <strong>A document's parts, their sections and its text's blocks are origins</strong> (<see cref="ContentNode.IsOrigin"/>): what is
/// inside each counts from where it starts, and it says no offset of its own, following the piece before it. So a block a change moves
/// along is the very block it was, and whatever was kept of it is found again (<see cref="Origin"/>).
/// </para>
/// <para>
/// A reading may be of a stretch of a document read again on its own (<see cref="Again"/>): told the elements standing open round it,
/// which a closing tag inside it may close, and where the origin it is read in starts.
/// </para>
/// </summary>
internal sealed class OdtReading
{
    private readonly string _source;
    private int _at;

    /// <summary>The names of the elements open, innermost last — those round a stretch read again included — what a closing tag is matched against.</summary>
    private readonly List<string> _open;

    /// <summary>Where the origin what is being read counts from starts, in this reading's characters: the part, section or block it is in.</summary>
    private int _base;

    /// <summary>
    /// How many characters of the text's blocks to read before stopping at the next block — or null for a reading of all it is handed. What is not
    /// read then stands as one leaf of the document's characters, held where they are (<see cref="_whole"/>), from <see cref="_wholeFrom"/> on.
    /// </summary>
    private readonly int? _stopAfter;

    /// <summary>Where the text's blocks began, in this reading's characters, once the reading came to them.</summary>
    private int? _textFrom;

    /// <summary>Where the reading stopped, in this reading's characters, short of what it was handed.</summary>
    private int? _stoppedAt;

    /// <summary>The whole document's characters, and where in them this reading's first stands — for what a reading that stops leaves unread.</summary>
    private readonly IContentCharacters? _whole;
    private readonly int _wholeFrom;

    /// <summary>
    /// Lists to gather a piece's parts in, handed back once the piece is made: what an element holds is gathered into one and held as an array of
    /// exactly as many parts, so a reading neither grows a list for every piece nor holds one's spare room.
    /// </summary>
    private readonly Stack<List<ContentNode>> _spare = new();

    /// <summary>An empty list to gather parts in.</summary>
    private List<ContentNode> Rent() => _spare.TryPop(out var list) ? list : new List<ContentNode>(8);

    /// <summary>A list to gather parts in, holding <paramref name="first"/>.</summary>
    private List<ContentNode> Rented(ContentNode first)
    {
        var list = Rent();
        list.Add(first);
        return list;
    }

    /// <summary>What <paramref name="gathered"/> holds, as exactly as many parts — the list handed back for the next piece.</summary>
    private ContentNode[] Made(List<ContentNode> gathered)
    {
        var parts = gathered.Count == 0 ? [] : CollectionsMarshal.AsSpan(gathered).ToArray();
        gathered.Clear();
        _spare.Push(gathered);
        return parts;
    }

    /// <summary>A reading of a whole document.</summary>
    public OdtReading(string source) : this(source, [], 0) { }

    /// <summary>
    /// A reading of <paramref name="source"/>, a stretch standing inside the elements named by <paramref name="around"/>, outermost first, in the
    /// origin starting <paramref name="frame"/> characters from the stretch's first.
    /// </summary>
    private OdtReading(string source, IReadOnlyList<string> around, int frame)
    {
        _source = source;
        _open = [.. around];
        _base = frame;
    }

    /// <summary>
    /// A reading of <paramref name="source"/> as <see cref="OdtReading(string, IReadOnlyList{string}, int)"/> does, which stops before the first of the
    /// text's blocks past <paramref name="stopAfter"/> characters of them — <paramref name="source"/> being <paramref name="whole"/>'s characters from
    /// <paramref name="wholeFrom"/> on, what is not read standing for the rest of them.
    /// </summary>
    private OdtReading(string source, IReadOnlyList<string> around, int frame, int stopAfter, IContentCharacters whole, int wholeFrom) : this(source, around, frame)
    {
        _stopAfter = stopAfter;
        _whole = whole;
        _wholeFrom = wholeFrom;
    }

    /// <summary>How long a stretch past the characters to read is handed to a reading that stops, so the block it stops after is read whole.</summary>
    private const int Slack = 4096;

    /// <summary>
    /// <paramref name="characters"/> read from their start, stopping before the first block of the text past <paramref name="stopAfter"/> characters of
    /// its blocks: the tree, standing for every character — what is not read held as one leaf inside the text, where it stands open — and where the
    /// reading stopped; or read whole, where it came to the end first. Handed a stretch a little past where it may stop, and one twice as long while
    /// that is not enough, so only what it reads is copied.
    /// </summary>
    public static (ContentNode Tree, int? ReadTo) StoppingInTheText(IContentCharacters characters, int stopAfter)
    {
        var length = (int)Math.Min(characters.Length, (long)stopAfter + Slack);

        while (true)
        {
            var reading = new OdtReading(characters.Slice(0, length), [], 0, stopAfter, characters, 0);
            var tree = reading.Read();

            if (reading._stoppedAt is { } stopped) return (tree, stopped);
            if (length == characters.Length) return (tree, null);

            length = (int)Math.Min(characters.Length, 2L * length);
        }
    }

    /// <summary>
    /// <paramref name="before"/> — a reading of <paramref name="characters"/> that stopped at <paramref name="readTo"/> inside the text — read on from
    /// there, stopping again before the first block past <paramref name="stopAfter"/> characters on, or, come to the end of the text, closing what stood
    /// open round it and reading what follows: the tree, what was added to it, told down the elements standing open (<see cref="SyntaxChange"/>), and
    /// where it stopped now — null where it read to the end. Null where <paramref name="before"/> did not stop inside a document's text.
    /// </summary>
    public static (ContentNode Tree, SyntaxChange Change, int? ReadTo)? OnFromWhereItStopped(ContentNode before, int readTo, IContentCharacters characters, int stopAfter)
    {
        // What stood open where the reading stopped — the document, its part, the part's body and the body's text — each the last of what holds it,
        // the text holding what was not read last.
        var open = new List<ContentNode> { before };
        while (open.Count < 4 && open[^1].Children is { Count: > 0 } held && held[^1].Kind == OdtKinds.Element) open.Add(held[^1]);

        if (open.Count != 4 || open[3].Children is not { Count: > 0 } inText || inText[^1].Kind != Kinds.Unreached || UnreadFrom(before) != readTo) return null;

        // Where the part and its body start, from what stands before each in what holds it.
        var partStart = WidthBefore(open[0]);
        var bodyStart = partStart + WidthBefore(open[1]);
        string[] around = [NameOf(open[1]), NameOf(open[2]), NameOf(open[3])];

        var left = characters.Length - readTo;
        var length = (int)Math.Min(left, (long)stopAfter + Slack);

        while (true)
        {
            var reading = new OdtReading(characters.Slice(readTo, length), around, bodyStart - readTo, stopAfter, characters, readTo) { _textFrom = 0 };
            var read = reading.Rent();
            reading.Content(read);

            if (reading._stoppedAt is { } stopped)
            {
                var made = reading.Made(read);
                var text = open[3].With(open[3].Children.Spliced(inText.Count - 1, 1, made));
                List<ChildChange> told = [ChildChange.Spliced(inText.Count - 1, 1, made.Length)];

                // Each element standing open is the one it was with what it holds read on.
                var tree = text;
                for (var level = 2; level >= 0; level--)
                {
                    var holder = open[level];
                    var at = holder.Children.Count - 1;
                    tree = holder.With(holder.Children.Spliced(at, 1, [tree]));
                    told = [ChildChange.Inside(at, told)];
                }

                return (tree, new SyntaxChange(before, told), readTo + stopped);
            }

            // Come to the end of the text, everything after it is read with it: the closing tags and whatever follows them.
            if (length == left) return reading.ClosingWhatStoodOpen(before, open, read, [partStart - readTo, bodyStart - readTo, bodyStart - readTo]);

            length = (int)Math.Min(left, 2L * length);
        }
    }

    /// <summary>
    /// The document <paramref name="before"/> stood open in — its elements <paramref name="open"/>, the document first — with <paramref name="read"/>,
    /// what was read on inside the text to its end, put in place of what was not read: each element standing open then closed where its own tag
    /// closes it, or said never to be, and what follows it in what holds it read — the part, its body and its text each counting from where
    /// <paramref name="frames"/> says, in this reading's characters.
    /// </summary>
    private (ContentNode Tree, SyntaxChange Change, int? ReadTo) ClosingWhatStoodOpen(ContentNode before, List<ContentNode> open, List<ContentNode> read, int[] frames)
    {
        ContentNode? closed = null;
        List<ChildChange> told = [];

        for (var level = 3; level >= 0; level--)
        {
            var holder = open[level];
            var at = holder.Children.Count - 1;
            _base = level > 0 ? frames[level - 1] : -_wholeFrom;

            // In place of what stood open: the element closed below it and what follows that here — or, in the text, the blocks read on.
            var tail = new List<ContentNode>();
            if (closed is not null) tail.Add(closed);

            if (level == 3)
            {
                tail.AddRange(read);
            }
            else
            {
                Content(tail);

                // At the document's top, a closing tag that closes nothing open is read as itself, and the reading goes on past it.
                while (level == 0 && _at < _source.Length)
                {
                    tail.Add(Stray());
                    Content(tail);
                }
            }

            var closedHere = level > 0 && Starts("</") && ClosingName() is { } closing && closing == _open[^1];
            if (closedHere) tail.Add(ClosingTag());

            List<ChildChange> changes = level == 3 ? [ChildChange.Spliced(at, 1, tail.Count)]
                : tail.Count > 1 ? [ChildChange.Inside(at, told), ChildChange.Spliced(at + 1, 0, tail.Count - 1)]
                : [ChildChange.Inside(at, told)];

            var children = holder.Children.Spliced(at, 1, CollectionsMarshal.AsSpan(tail));
            if (level == 0) return (holder.With(children), new SyntaxChange(before, changes), null);

            // Left open, where the tag here closes something holding it, or the source ends.
            if (!closedHere)
            {
                children = children.Spliced(0, 1, [holder.Children[0].Saying($"<{_open[^1]}> is never closed.")]);
                changes.Insert(0, ChildChange.Spliced(0, 1, 1));
            }

            _open.RemoveAt(_open.Count - 1);
            closed = holder.With(children);
            told = changes;
        }

        throw new InvalidOperationException("Every element standing open is closed before the document's top is.");
    }

    /// <summary>How wide what <paramref name="holder"/> holds before its last part is.</summary>
    private static int WidthBefore(ContentNode holder)
    {
        var width = 0;
        for (var at = 0; at < holder.Children.Count - 1; at++) width += holder.Children[at].Width;

        return width;
    }

    /// <summary>
    /// Where a reading of a document that stopped inside its text stopped — the start of what it holds as not read, the last thing the text holds — or
    /// null where it read all of it.
    /// </summary>
    internal static int? UnreadFrom(ContentNode tree)
    {
        var node = tree;

        while (node.Children is { Count: > 0 } held)
        {
            var last = held[^1];
            if (last.Kind == Kinds.Unreached) return tree.Width - last.Width;
            if (last.Kind != OdtKinds.Element) return null;

            node = last;
        }

        return null;
    }

    /// <summary>Whether what is being read stands among the blocks of a document's text: what a body's text holds.</summary>
    private bool WithinTheText() =>
        _open.Count == Block && LocalName(_open[1]).SequenceEqual("body") && LocalName(_open[2]).SequenceEqual("text");

    /// <summary>A name as written with its prefix taken off.</summary>
    private static ReadOnlySpan<char> LocalName(string name) => name.AsSpan(name.IndexOf(':') + 1);

    /// <summary>
    /// Stops the reading where it is, among the text's blocks: what is not read — from here to the end of the document — added to
    /// <paramref name="parts"/> as one leaf of its characters where they are, which every element standing open round it holds as it stands.
    /// </summary>
    private void Stop(List<ContentNode> parts)
    {
        var from = _wholeFrom + _at;
        parts.Add(ContentNode.Leaf(Kinds.Unreached, _whole!, from, _whole!.Length - from, Roles.Trivia, At(_at)));
        _stoppedAt = _at;
        _at = _source.Length;
    }

    /// <summary>The document, read whole — or as far as a reading that stops reads it.</summary>
    public ContentNode Read()
    {
        var parts = Rent();
        Content(parts);

        // A closing tag that closes nothing open is read as itself and the reading goes on past it, so the content never stops short.
        while (_at < _source.Length && _stoppedAt is null)
        {
            parts.Add(Stray());
            Content(parts);
        }

        return new BlockNode(OdtParser.Language, Made(parts), offset: _source.Length > 0 ? 0 : null);
    }

    /// <summary>
    /// <paramref name="source"/> — what an element holding the elements named by <paramref name="around"/> holds from one of its parts to another —
    /// read again on its own as the parts it is, in the origin starting <paramref name="frame"/> characters from its first: or null where it does
    /// not read as it would where it stands — it runs past its own end, or an element in it is not closed by its own tag, so what it holds would
    /// turn on what follows it.
    /// </summary>
    public static IReadOnlyList<ContentNode>? Again(string source, IReadOnlyList<string> around, int frame)
    {
        var reading = new OdtReading(source, around, frame);
        var parts = reading.Rent();
        reading.Content(parts);

        if (reading._at != source.Length) return null;

        foreach (var part in parts)
            if (part.Kind == OdtKinds.Element && !Closed(part)) return null;

        return reading.Made(parts);
    }

    /// <summary>Whether <paramref name="element"/> ends where its own tag closes it — or is one tag that closes itself — rather than where what holds it does.</summary>
    internal static bool Closed(ContentNode element)
    {
        if (element.Children.Count == 0 || element.Children[0].Trouble is not null) return false;

        var last = element.Children[^1];
        if (last.Kind == OdtKinds.Tag && last.Role == Roles.Close) return last.Trouble is null;

        // One tag closing itself: its own last mark is '/>'.
        return element.Children.Count == 1 && last.Children.Count > 0 && last.Children[^1] is { Kind: OdtKinds.Mark, Role: Roles.Close } mark && mark.Text == "/>";
    }

    /// <summary>The name an element's opening tag gives it, as written.</summary>
    internal static string NameOf(ContentNode element) =>
        element.Children.Count > 0 && element.Children[0].Kind == OdtKinds.Tag ? element.Children[0].Part(Roles.Name)?.Text ?? string.Empty : string.Empty;

    // ── Origins ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Whether an element standing inside <paramref name="depth"/> others is an origin: a part of the document (<c>office:document-content</c>,
    /// <c>office:document-styles</c> …), one of a part's sections (its styles, its automatic styles, its body …), or a block of its text — what
    /// <c>office:body</c>'s <c>office:text</c> holds. Those are what a change moves along, and what the stages and the builder keep their work by.
    /// </summary>
    private static bool Origin(int depth) => depth is Part or Section or Block;

    /// <summary>
    /// Whether an element standing inside <paramref name="depth"/> others stands above the text's blocks — a part, a part's section, the text — holding
    /// them rather than standing among them or inside one: what a stage told of a change follows it down through, working out afresh only the blocks it reached.
    /// </summary>
    internal static bool AboveBlocks(int depth) => depth < Block;

    /// <summary>How deep a part of the document stands: at its top.</summary>
    private const int Part = 0;

    /// <summary>How deep a part's sections stand: inside the part.</summary>
    private const int Section = 1;

    /// <summary>How deep the text's blocks stand: inside the part, its body and its text.</summary>
    private const int Block = 3;

    /// <summary>Where <paramref name="position"/> in this reading's characters stands, counting from the origin it is read in.</summary>
    private int At(int position) => position - _base;

    // ── Content ─────────────────────────────────────────────────────────────

    /// <summary>
    /// What an element holds — or the document does — read into <paramref name="parts"/> up to a closing tag, which is left for whoever
    /// it closes, or the end.
    /// </summary>
    private void Content(List<ContentNode> parts)
    {
        while (_at < _source.Length && _stoppedAt is null)
        {
            // A reading that stops stops before a block of the text once it has read enough of them.
            if (_stopAfter is { } after && WithinTheText() && !Starts("</"))
            {
                _textFrom ??= _at;
                if (_at - _textFrom.Value >= after)
                {
                    Stop(parts);
                    return;
                }
            }

            if (_source[_at] != '<')
            {
                Characters(parts, '<');
                continue;
            }

            // A closing tag ends what is open here when it closes this or something holding it; one closing nothing open is itself.
            if (Starts("</"))
            {
                if (_open.Count == 0 || (ClosingName() is { } closing && _open.Contains(closing))) return;

                parts.Add(Stray());
                continue;
            }

            if (Starts("<!--")) { parts.Add(Until(OdtKinds.Comment, "-->", "This comment is never closed.")); continue; }
            if (Starts("<![CDATA[")) { parts.Add(Until(OdtKinds.CData, "]]>", "This CDATA section is never closed.")); continue; }
            if (Starts("<?")) { parts.Add(Until(OdtKinds.Instruction, "?>", "This instruction is never closed.")); continue; }
            if (Starts("<!")) { parts.Add(Until(OdtKinds.Declaration, ">", "This declaration is never closed.")); continue; }

            if (_at + 1 < _source.Length && IsNameStart(_source[_at + 1]))
            {
                parts.Add(Element());
                continue;
            }

            parts.Add(ContentNode.Leaf(OdtKinds.Text, "<", Roles.Element, "A '<' that opens no tag.", At(_at)));
            _at++;
        }
    }

    /// <summary>Characters up to <paramref name="stop"/> or the end: runs of them standing for themselves, and the references among them.</summary>
    private void Characters(List<ContentNode> parts, char stop)
    {
        var start = _at;

        // Characters standing among origins — the line ends between a text's blocks — are origins as those are, following the piece before
        // them, so a change moving them along moves the very characters they were.
        var follows = Origin(_open.Count);
        ContentNode Text(int from, int to) => follows
            ? ContentNode.OriginLeaf(OdtKinds.Text, _source[from..to])
            : ContentNode.Leaf(OdtKinds.Text, _source[from..to], Roles.Element, offset: At(from));

        while (_at < _source.Length && _source[_at] != stop)
        {
            if (_source[_at] != '&')
            {
                _at++;
                continue;
            }

            if (_at > start) parts.Add(Text(start, _at));

            parts.Add(Reference());
            start = _at;
        }

        if (_at > start) parts.Add(Text(start, _at));
    }

    /// <summary>
    /// A reference at <c>&amp;</c>: the character it spells hung beneath it, where it spells one — or the ampersand alone, held as written
    /// with why, where it does not.
    /// </summary>
    private ContentNode Reference()
    {
        var start = _at;
        var end = start + 1;

        while (end < _source.Length && end - start <= 32 && (char.IsAsciiLetterOrDigit(_source[end]) || _source[end] == '#')) end++;

        if (end < _source.Length && _source[end] == ';' && Spelled(_source.AsSpan(start + 1, end - start - 1)) is { } spelled)
        {
            _at = end + 1;

            return ContentNode.Branch(OdtKinds.Reference,
            [
                ContentNode.Leaf(OdtKinds.Text, _source[start.._at], Roles.Name, offset: At(start)),
                ContentNode.Branch(OdtKinds.Reference, [ContentNode.Holding(OdtKinds.Reference, OdtRoles.Spelled, spelled)], Roles.Derived),
            ], Roles.Element, At(start));
        }

        _at = start + 1;
        return ContentNode.Leaf(OdtKinds.Text, "&", Roles.Element, "An '&' that spells no character: write it as &amp;.", At(start));
    }

    /// <summary>The character a reference's name spells — one of XML's five, or a number — or null where it spells none.</summary>
    internal static string? Spelled(ReadOnlySpan<char> name)
    {
        switch (name)
        {
            case "amp": return "&";
            case "lt": return "<";
            case "gt": return ">";
            case "quot": return "\"";
            case "apos": return "'";
        }

        if (name.Length < 2 || name[0] != '#') return null;

        var hex = name[1] is 'x' or 'X';
        var digits = name[(hex ? 2 : 1)..];

        if (digits.Length == 0
            || !int.TryParse(digits, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var code)
            || code is <= 0 or > 0x10FFFF || code is >= 0xD800 and <= 0xDFFF)
            return null;

        return char.ConvertFromUtf32(code);
    }

    /// <summary>Characters from here to the end of <paramref name="closing"/>, as one leaf of <paramref name="kind"/> — to the end of the source, saying why, where it never comes.</summary>
    private ContentNode Until(string kind, string closing, string unclosed)
    {
        var start = _at;
        var end = _source.IndexOf(closing, start + 2, StringComparison.Ordinal);

        if (end < 0)
        {
            _at = _source.Length;
            return ContentNode.Leaf(kind, _source[start..], Roles.Element, unclosed, At(start));
        }

        _at = end + closing.Length;
        return ContentNode.Leaf(kind, _source[start.._at], Roles.Element, offset: At(start));
    }

    // ── Elements ────────────────────────────────────────────────────────────

    /// <summary>
    /// An element at <c>&lt;</c>: its opening tag, and, unless that closes it, what it holds and its closing tag — an origin following the
    /// piece before it where it stands where one does (<see cref="Origin"/>), what it holds counting from where it starts.
    /// </summary>
    private ContentNode Element()
    {
        var start = _at;
        var origin = Origin(_open.Count);
        var frame = _base;
        if (origin) _base = start;

        var (open, name, empty, closed) = OpeningTag();
        var parts = Rented(open);

        if (!empty && closed)
        {
            _open.Add(name);
            Content(parts);
            _open.RemoveAt(_open.Count - 1);

            // Closed by its own tag; or left open, where the tag here closes something holding it — or the source ends; or standing open round
            // where the reading stopped, which says nothing of how it closes.
            if (_stoppedAt is not null)
            {
            }
            else if (Starts("</") && ClosingName() is { } closing && closing == name)
            {
                parts.Add(ClosingTag());
            }
            else
            {
                parts[0] = open.Saying($"<{name}> is never closed.");
            }
        }

        _base = frame;
        return origin ? ContentNode.OriginBranch(OdtKinds.Element, Made(parts)) : ContentNode.Branch(OdtKinds.Element, Made(parts), Roles.Element, At(start));
    }

    /// <summary>
    /// The opening tag at <c>&lt;</c>: its name, its attributes, and whether it closed itself (<c>/&gt;</c>) — or ran out before closing at
    /// all, where it is held as far as it went and says so.
    /// </summary>
    private (ContentNode Tag, string Name, bool Empty, bool Closed) OpeningTag()
    {
        var start = _at;
        var parts = Rented(Mark(1, Roles.Open));

        var name = Name();
        parts.Add(ContentNode.Leaf(OdtKinds.Name, name, Roles.Name, offset: At(_at - name.Length)));

        while (_at < _source.Length)
        {
            var spaceStart = _at;
            var space = Space();

            if (Starts("/>"))
            {
                if (space is not null) parts.Add(space);
                parts.Add(Mark(2, Roles.Close));
                return (ContentNode.Branch(OdtKinds.Tag, Made(parts), Roles.Open, At(start)), name, true, true);
            }

            if (_at < _source.Length && _source[_at] == '>')
            {
                if (space is not null) parts.Add(space);
                parts.Add(Mark(1, Roles.Close));
                return (ContentNode.Branch(OdtKinds.Tag, Made(parts), Roles.Open, At(start)), name, false, true);
            }

            if (_at < _source.Length && IsNameStart(_source[_at]))
            {
                parts.Add(Attribute(space, spaceStart));
                continue;
            }

            if (space is not null) parts.Add(space);

            // Something no tag holds, before the tag closes: held as written, and the tag ends where it stands.
            if (_at >= _source.Length || _source[_at] == '<') break;

            parts.Add(ContentNode.Leaf(OdtKinds.Text, _source[_at].ToString(), Roles.Trivia, "Nothing in a tag can be written here.", At(_at)));
            _at++;
        }

        var tag = ContentNode.Branch(OdtKinds.Tag, Made(parts), Roles.Open, At(start)).Saying($"<{name} is never finished.");
        return (tag, name, false, false);
    }

    /// <summary>An attribute: <paramref name="before"/> it, starting at <paramref name="beforeStart"/>, its name, its sign and its quoted value — as far as it was written.</summary>
    private ContentNode Attribute(ContentNode? before, int beforeStart)
    {
        var start = before is not null ? beforeStart : _at;
        var parts = Rent();
        if (before is not null) parts.Add(before);

        var name = Name();
        parts.Add(ContentNode.Leaf(OdtKinds.Name, name, Roles.Name, offset: At(_at - name.Length)));

        if (Space() is { } gap) parts.Add(gap);

        if (_at >= _source.Length || _source[_at] != '=')
            return ContentNode.Branch(OdtKinds.Attribute, Made(parts), Roles.Element, At(start)).Saying($"{name} has no value.");

        parts.Add(Mark(1, Roles.Separator));
        if (Space() is { } after) parts.Add(after);

        if (_at >= _source.Length || _source[_at] is not ('"' or '\''))
            return ContentNode.Branch(OdtKinds.Attribute, Made(parts), Roles.Element, At(start)).Saying($"{name}'s value is not in quotes.");

        var quote = _source[_at];
        parts.Add(Mark(1, Roles.Open));

        var value = Rent();
        var valueStart = _at;
        Characters(value, quote);
        parts.Add(ContentNode.Branch(OdtKinds.Value, Made(value), Roles.Body, At(valueStart)));

        if (_at < _source.Length) parts.Add(Mark(1, Roles.Close));
        else return ContentNode.Branch(OdtKinds.Attribute, Made(parts), Roles.Element, At(start)).Saying($"{name}'s value is never closed.");

        return ContentNode.Branch(OdtKinds.Attribute, Made(parts), Roles.Element, At(start));
    }

    /// <summary>The closing tag at <c>&lt;/</c>.</summary>
    private ContentNode ClosingTag()
    {
        var start = _at;
        var parts = Rented(Mark(2, Roles.Open));

        var name = Name();
        parts.Add(ContentNode.Leaf(OdtKinds.Name, name, Roles.Name, offset: At(_at - name.Length)));

        if (Space() is { } space) parts.Add(space);

        if (_at < _source.Length && _source[_at] == '>')
        {
            parts.Add(Mark(1, Roles.Close));
            return ContentNode.Branch(OdtKinds.Tag, Made(parts), Roles.Close, At(start));
        }

        return ContentNode.Branch(OdtKinds.Tag, Made(parts), Roles.Close, At(start)).Saying($"</{name} is never finished.");
    }

    /// <summary>A closing tag that closes nothing open — read as itself, so the reading goes on.</summary>
    private ContentNode Stray()
    {
        var tag = ClosingTag();
        var name = ClosedName(tag);

        return tag.Saying($"</{name}> closes nothing that is open.");
    }

    private static string ClosedName(ContentNode tag) => tag.Part(Roles.Name)?.Text ?? string.Empty;

    /// <summary>The name a closing tag at <c>&lt;/</c> closes, read without moving on — or null where none is written.</summary>
    private string? ClosingName()
    {
        var at = _at + 2;
        var start = at;

        while (at < _source.Length && IsNameCharacter(_source[at])) at++;

        return at > start ? _source[start..at] : null;
    }

    // ── Characters ──────────────────────────────────────────────────────────

    private bool Starts(string what) => string.CompareOrdinal(_source, _at, what, 0, what.Length) == 0;

    /// <summary>The mark of <paramref name="length"/> characters here, as a leaf in <paramref name="role"/>.</summary>
    private ContentNode Mark(int length, string role)
    {
        var start = _at;
        _at = Math.Min(_at + length, _source.Length);

        return ContentNode.Leaf(OdtKinds.Mark, _source[start.._at], role, offset: At(start));
    }

    /// <summary>A name here — what is written of one, which may be nothing.</summary>
    private string Name()
    {
        var start = _at;
        while (_at < _source.Length && IsNameCharacter(_source[_at])) _at++;

        return _source[start.._at];
    }

    /// <summary>The space here, as trivia — or null where there is none.</summary>
    private ContentNode? Space()
    {
        var start = _at;
        while (_at < _source.Length && _source[_at] is ' ' or '\t' or '\r' or '\n') _at++;

        return _at > start ? ContentNode.Leaf(Kinds.Space, _source[start.._at], Roles.Trivia, offset: At(start)) : null;
    }

    private static bool IsNameStart(char c) => char.IsLetter(c) || c is '_' or ':';

    private static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c) || c is '_' or ':' or '-' or '.' || c == '·';
}
