using Nexaflow.Markdown.Ast;
using System.Collections.Frozen;

namespace Nexaflow.Markdown.Pdf;

/// <summary>
/// One reading of a PDF written as text (<see cref="PdfParser"/>): a walk along the characters, a piece at a time, every piece a
/// leaf of the characters it was read from or a branch of such leaves.
/// </summary>
internal sealed class PdfParsing(string source, int from = 0)
{
    /// <summary>How deep arrays and dictionaries are read inside one another before the rest is read flat: past any real document.</summary>
    private const int Deepest = 256;

    /// <summary>What opens a page's stretch, at the start of a line.</summary>
    internal const string PageMarker = "%%Page ";

    /// <summary>What opens the stretch the pages share, at the start of a line.</summary>
    private const string SharedMarker = "%%Shared";

    private readonly int _from = from;
    private int _at = from;
    private int _depth;

    /// <summary>
    /// The sections read from where the reading starts. With <paramref name="cutsAtPages"/>, one section, stopped where the next
    /// opens — or, out of characters short of the end of the reading (<paramref name="ends"/> false), asking for more.
    /// </summary>
    public ContentParse Read(bool cutsAtPages, bool ends)
    {
        var sections = new List<ContentNode>();

        while (_at < source.Length)
        {
            sections.Add(Section());

            if (_at >= source.Length) break;
            if (cutsAtPages) return new ContentParse(Rooted(sections)) { Stopped = _at };
        }

        if (cutsAtPages && !ends) return new ContentParse(Rooted(sections)) { NeedsMore = true };

        return ContentParse.Of(Rooted(sections));
    }

    private BlockNode Rooted(List<ContentNode> sections) => new(PdfParser.Language, sections, offset: source.Length > _from ? _from : null);

    // ── Sections and objects ────────────────────────────────────────────────

    /// <summary>What the pages share, or one page: from where reading stands to where the next page opens.</summary>
    private ContentNode Section()
    {
        var start = _at;
        var parts = new List<ContentNode>();
        var kind = PdfKinds.Shared;

        if (AtPageMarker())
        {
            kind = PdfKinds.Page;
            parts.Add(Marker());
        }

        while (_at < source.Length && !AtPageMarker())
        {
            if (Trivia(parts, markers: true)) continue;

            if (AtWord("trailer")) parts.Add(Trailer());
            else if (ObjectAhead()) parts.Add(Object());
            else parts.Add(Unreadable(Word(), "Only objects are written here: a number, its generation and obj, then what it holds."));
        }

        return ContentNode.Branch(kind, parts, offset: start);
    }

    /// <summary>A section's opening line, to its line end.</summary>
    private ContentNode Marker()
    {
        var start = _at;
        while (_at < source.Length && source[_at] is not ('\n' or '\r')) _at++;

        return Leaf(PdfKinds.Marker, start, Roles.Name);
    }

    /// <summary><c>trailer</c> and the dictionary after it.</summary>
    private ContentNode Trailer()
    {
        var start = _at;
        var parts = new List<ContentNode> { Keyword("trailer", Roles.Name) };
        Trivia(parts);

        if (At("<<")) parts.Add(Value(content: false));
        else return ContentNode.Branch(PdfKinds.Trailer, parts, offset: start).Saying("The trailer is a dictionary: << /Root 1 0 R >>.");

        return ContentNode.Branch(PdfKinds.Trailer, parts, offset: start);
    }

    /// <summary><c>7 0 obj</c>, the value, any stream, <c>endobj</c>.</summary>
    public ContentNode Object()
    {
        var start = _at;
        var parts = new List<ContentNode> { Number(PdfRoles.ObjectNumber) };
        Spaces(parts);
        parts.Add(Number(PdfRoles.Generation));
        Spaces(parts);
        parts.Add(Keyword("obj", Roles.Open));

        string? trouble = null;
        var valued = false;
        var streamed = false;

        while (true)
        {
            Trivia(parts);

            if (AtWord("endobj"))
            {
                parts.Add(Keyword("endobj", Roles.Close));
                break;
            }

            if (_at >= source.Length || AtPageMarker() || AtWord("trailer") || ObjectAhead())
            {
                trouble = "An object ends with endobj.";
                break;
            }

            if (AtWord("stream") && valued && !streamed)
            {
                parts.Add(Stream());
                streamed = true;
            }
            else if (!valued && !streamed && StartsValue())
            {
                parts.Add(Value(content: false).As(Roles.Body));
                valued = true;
            }
            else
            {
                parts.Add(Unreadable(Word(), streamed ? "Only endobj follows an object's stream." : "An object holds one value."));
            }
        }

        var written = ContentNode.Branch(PdfKinds.Object, parts, offset: start);
        return trouble is null ? written : written.Saying(trouble);
    }

    /// <summary><c>stream</c>, its line end, the operations it holds, <c>endstream</c>.</summary>
    private ContentNode Stream()
    {
        var start = _at;
        var parts = new List<ContentNode> { Keyword("stream", Roles.Open) };

        var eol = _at;
        if (At("\r\n")) _at += 2;
        else if (_at < source.Length && source[_at] is '\n' or '\r') _at++;
        if (_at > eol) parts.Add(Leaf(Kinds.Space, eol, Roles.Trivia));

        parts.Add(Content());

        if (AtWord("endstream")) parts.Add(Keyword("endstream", Roles.Close));
        else return ContentNode.Branch(PdfKinds.Stream, parts, offset: start).Saying("A stream ends with endstream.");

        return ContentNode.Branch(PdfKinds.Stream, parts, offset: start);
    }

    // ── Operations ──────────────────────────────────────────────────────────

    /// <summary>The operations a stream holds, up to its <c>endstream</c> — or a line opening another object or a page, if it never says one.</summary>
    private ContentNode Content()
    {
        var start = _at;
        var parts = new List<ContentNode>();
        var operands = new List<ContentNode>();

        while (_at < source.Length && !AtWord("endstream") && !(AtLineStart() && (AtPageMarker() || AtWord("endobj"))))
        {
            if (Trivia(operands.Count == 0 ? parts : operands)) continue;

            if (Regular(source[_at]))
            {
                var end = WordEnd(_at);
                var word = source.AsSpan(_at, end - _at);

                if (IsNumber(word) || word is "true" or "false" or "null")
                {
                    operands.Add(Value(content: true));
                    continue;
                }

                if (word is "BI")
                {
                    Unfinished(parts, operands);
                    parts.Add(InlineImage());
                    continue;
                }

                operands.Add(Leaf(PdfKinds.Operator, _at, Roles.Name, end - _at));
                parts.Add(ContentNode.Branch(PdfKinds.Operation, operands.ToArray(), offset: operands[0].Offset));
                operands.Clear();
                continue;
            }

            operands.Add(StartsValue() ? Value(content: true) : Unreadable(Word(), "Nothing in a stream starts with this."));
        }

        Unfinished(parts, operands);

        return ContentNode.Branch(PdfKinds.Content, parts, Roles.Body, offset: start);
    }

    /// <summary>Operands read with no operator after them: an operation saying so, or, where they were only space, that space.</summary>
    private static void Unfinished(List<ContentNode> parts, List<ContentNode> operands)
    {
        if (operands.Count == 0) return;

        if (operands.All(operand => operand.Role == Roles.Trivia)) parts.AddRange(operands);
        else parts.Add(ContentNode.Branch(PdfKinds.Operation, operands.ToArray(), offset: operands[0].Offset).Saying("Operands are followed by the operator that uses them."));

        operands.Clear();
    }

    /// <summary><c>BI</c>, the picture's entries, <c>ID</c>, its data, <c>EI</c>.</summary>
    private ContentNode InlineImage()
    {
        var start = _at;
        var parts = new List<ContentNode> { Keyword("BI", Roles.Open) };
        int? length = null;

        while (true)
        {
            Trivia(parts);
            if (_at >= source.Length || AtWord("ID") || AtWord("EI") || AtWord("endstream")) break;

            if (source[_at] == '/')
            {
                var entry = Entry(content: true);
                parts.Add(entry);
                length ??= Length(entry);
            }
            else
            {
                parts.Add(Unreadable(Word(), "A picture's dictionary is names, each with its value."));
            }
        }

        if (!AtWord("ID")) return ContentNode.Branch(PdfKinds.InlineImage, parts, offset: start).Saying("A picture's data follows ID.");

        parts.Add(Keyword("ID", Roles.Separator));
        if (_at < source.Length && IsSpace(source[_at])) parts.Add(Leaf(Kinds.Space, _at++, Roles.Trivia, 1));

        var data = _at;
        var end = length is { } said && data + said <= source.Length ? data + said : DataEnd(data);

        if (end > data) parts.Add(Leaf(PdfKinds.ImageData, data, Roles.Silent, end - data));
        _at = end;

        Trivia(parts);

        if (AtWord("EI")) parts.Add(Keyword("EI", Roles.Close));
        else return ContentNode.Branch(PdfKinds.InlineImage, parts, offset: start).Saying("A picture's data ends with EI.");

        return ContentNode.Branch(PdfKinds.InlineImage, parts, offset: start);
    }

    /// <summary>How long a picture's data is, where its entry <c>/L</c> or <c>/Length</c> says.</summary>
    private static int? Length(ContentNode entry)
    {
        if (entry.Part(PdfRoles.Key) is not { Text: "/L" or "/Length" } || entry.Part(PdfRoles.Value) is not { Kind: Kinds.Number } value) return null;

        return int.TryParse(value.Text, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var length) && length >= 0
            ? length
            : null;
    }

    /// <summary>
    /// Where an inline picture's data, from <paramref name="data"/>, ends when its dictionary does not say how long it is: before the first
    /// <c>EI</c> standing alone that operators follow. A picture's bytes are anything, so <c>EI</c> with a space either side turns up
    /// inside a large one by chance, and a writer may set <c>EI</c> straight after the last byte with no space at all — so where it stands
    /// alone is not enough; what follows it has to read as a stream's operations (<see cref="ReadsAsOperators"/>).
    /// </summary>
    private int DataEnd(int data)
    {
        for (var at = data; at + 1 < source.Length; at++)
        {
            if (source[at] != 'E' || source[at + 1] != 'I') continue;
            if (at + 2 < source.Length && Regular(source[at + 2])) continue;
            if (!ReadsAsOperators(at + 2)) continue;

            return at > data && IsSpace(source[at - 1]) ? at - 1 : at;
        }

        return source.Length;
    }

    /// <summary>
    /// How many characters after an inline picture's <c>EI</c>, outside strings, have to read as a stream's before it is taken for the
    /// picture's end without an operation's operator among them: so many printable in a row is no run of compressed data.
    /// </summary>
    private const int OperatorsLookedAt = 256;

    /// <summary>How many operations after an inline picture's <c>EI</c> have to read as a stream's before it is taken for the picture's end.</summary>
    private const int OperationsLookedAt = 2;

    /// <summary>The operators a content stream says (ISO 32000-2, Annex A): a word after <c>EI</c> that is none of them is a picture's bytes.</summary>
    private static readonly FrozenSet<string> ContentOperators = new[]
    {
        "b", "B", "b*", "B*", "BDC", "BI", "BMC", "BT", "BX", "c", "cm", "CS", "cs", "d", "d0", "d1", "Do", "DP", "EI", "EMC", "ET", "EX",
        "f", "F", "f*", "G", "g", "gs", "h", "i", "ID", "j", "J", "K", "k", "l", "m", "M", "MP", "n", "q", "Q", "re", "RG", "rg", "ri",
        "s", "S", "SC", "sc", "SCN", "scn", "sh", "T*", "Tc", "Td", "TD", "Tf", "Tj", "TJ", "TL", "Tm", "Tr", "Ts", "Tw", "Tz", "v", "w",
        "W", "W*", "y", "'", "\"",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// Whether what follows <paramref name="from"/> reads as a stream's operations: operands and operators PDF knows, every character
    /// outside a string printable, until <see cref="OperationsLookedAt"/> operations are read, <see cref="OperatorsLookedAt"/> characters
    /// are, or the stream ends. A string is read to the bracket that closes it, its characters being anything; a comment to its line's end.
    /// A picture's bytes fail it within a few characters: a byte past printable, a word no operator, a string left open.
    /// </summary>
    private bool ReadsAsOperators(int from)
    {
        var (at, read, operations) = (from, 0, 0);

        while (true)
        {
            while (at < source.Length && IsSpace(source[at])) at++;
            if (at >= source.Length || string.CompareOrdinal(source, at, "endstream", 0, "endstream".Length) == 0) return true;
            if (read >= OperatorsLookedAt) return true;

            var c = source[at];
            if (c is < ' ' or > '~') return false;

            if (c == '(')
            {
                at = StringClosed(at);
                if (at < 0) return false;
                continue;
            }

            if (c == '%')
            {
                while (at < source.Length && source[at] is not ('\n' or '\r')) at++;
                continue;
            }

            if (!Regular(c))
            {
                (at, read) = (at + 1, read + 1);
                continue;
            }

            var end = WordEnd(at);
            var word = source.AsSpan(at, end - at);
            foreach (var letter in word)
                if (letter is < ' ' or > '~') return false;

            if (!IsNumber(word) && word is not ("true" or "false" or "null"))
            {
                if (!ContentOperators.GetAlternateLookup<ReadOnlySpan<char>>().Contains(word)) return false;
                if (++operations >= OperationsLookedAt) return true;
            }

            (at, read) = (end, read + word.Length);
        }
    }

    /// <summary>Where the string opening at <paramref name="at"/> ends, past its closing bracket — or -1, never closed.</summary>
    private int StringClosed(int at)
    {
        var depth = 0;

        for (; at < source.Length; at++)
        {
            var c = source[at];
            if (c == '\\') at++;
            else if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return at + 1;
        }

        return -1;
    }

    // ── Values ──────────────────────────────────────────────────────────────

    /// <summary>Whether what stands here starts a value.</summary>
    private bool StartsValue()
    {
        if (_at >= source.Length) return false;

        var c = source[_at];
        if (c is '/' or '(' or '<' or '[') return true;
        if (!Regular(c)) return false;

        var word = source.AsSpan(_at, WordEnd(_at) - _at);
        return IsNumber(word) || word is "true" or "false" or "null";
    }

    /// <summary>One value — a stream's operand where <paramref name="content"/>, which refers to no object.</summary>
    private ContentNode Value(bool content)
    {
        var c = source[_at];

        switch (c)
        {
            case '/':
                return Leaf(PdfKinds.Name, _at, Roles.Element, WordEnd(_at + 1) - _at);
            case '(':
                return StringValue();
            case '<' when At("<<"):
                return Dictionary(content);
            case '<':
                return Hex();
            case '[':
                return Array(content);
        }

        if (!Regular(c)) return Unreadable(Word(), "A value does not start with this.");

        var end = WordEnd(_at);
        var word = source.AsSpan(_at, end - _at);

        if (IsNumber(word)) return !content && ReferenceAhead() ? Reference() : Leaf(Kinds.Number, _at, Roles.Element, end - _at);
        if (word is "true" or "false") return Leaf(PdfKinds.Boolean, _at, Roles.Element, end - _at);
        if (word is "null") return Leaf(PdfKinds.Null, _at, Roles.Element, end - _at);

        return Unreadable(Word(), "A value is a number, a name, a string, an array, a dictionary, a reference, true, false or null.");
    }

    /// <summary><c>7 0 R</c>.</summary>
    private ContentNode Reference()
    {
        var start = _at;
        var parts = new List<ContentNode> { Number(PdfRoles.ObjectNumber) };
        Spaces(parts);
        parts.Add(Number(PdfRoles.Generation));
        Spaces(parts);
        parts.Add(Keyword("R", Roles.Name));

        return ContentNode.Branch(PdfKinds.Reference, parts, offset: start);
    }

    /// <summary><c>[</c>, values, <c>]</c>.</summary>
    private ContentNode Array(bool content)
    {
        if (_depth >= Deepest) return Unreadable(_at, 1, "Arrays and dictionaries are not held this deep inside one another.");

        var start = _at;
        var parts = new List<ContentNode> { Leaf(PdfKinds.Keyword, _at, Roles.Open, 1) };
        _depth++;

        try
        {
            while (true)
            {
                Trivia(parts);

                if (_at < source.Length && source[_at] == ']')
                {
                    parts.Add(Leaf(PdfKinds.Keyword, _at, Roles.Close, 1));
                    return ContentNode.Branch(PdfKinds.Array, parts, offset: start);
                }

                if (_at >= source.Length || Ends(content) || !StartsValue() && Regular(source[_at]))
                    return ContentNode.Branch(PdfKinds.Array, parts, offset: start).Saying("An array ends with ].");

                parts.Add(StartsValue() ? Value(content) : Unreadable(Word(), "An array holds values."));
            }
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary><c>&lt;&lt;</c>, entries, <c>&gt;&gt;</c>.</summary>
    private ContentNode Dictionary(bool content)
    {
        if (_depth >= Deepest) return Unreadable(_at, 2, "Arrays and dictionaries are not held this deep inside one another.");

        var start = _at;
        var parts = new List<ContentNode> { Leaf(PdfKinds.Keyword, _at, Roles.Open, 2) };
        _depth++;

        try
        {
            while (true)
            {
                Trivia(parts);

                if (At(">>"))
                {
                    parts.Add(Leaf(PdfKinds.Keyword, _at, Roles.Close, 2));
                    return ContentNode.Branch(PdfKinds.Dictionary, parts, offset: start);
                }

                if (_at >= source.Length || Ends(content) || !StartsValue() && Regular(source[_at]))
                    return ContentNode.Branch(PdfKinds.Dictionary, parts, offset: start).Saying("A dictionary ends with >>.");

                parts.Add(source[_at] == '/' ? Entry(content) : Unreadable(Word(), "A dictionary's keys are names."));
            }
        }
        finally
        {
            _depth--;
        }
    }

    /// <summary>A key, then its value.</summary>
    private ContentNode Entry(bool content)
    {
        var start = _at;
        var parts = new List<ContentNode> { Leaf(PdfKinds.Name, _at, PdfRoles.Key, WordEnd(_at + 1) - _at) };
        Trivia(parts);

        if (_at >= source.Length || At(">>") || Ends(content) || !StartsValue())
            return ContentNode.Branch(PdfKinds.Entry, parts, offset: start).Saying("A key is followed by its value.");

        parts.Add(Value(content).As(PdfRoles.Value));

        return ContentNode.Branch(PdfKinds.Entry, parts, offset: start);
    }

    /// <summary>
    /// <c>(</c> to the <c>)</c> that closes it — brackets inside it pair up, and one after a backslash is the bracket itself — or,
    /// never closed, to a line opening another object, a stream's end or a page.
    /// </summary>
    private ContentNode StringValue()
    {
        var start = _at++;
        var depth = 1;

        while (_at < source.Length)
        {
            var c = source[_at];

            if (c == '\\')
            {
                _at = Math.Min(source.Length, _at + 2);
                continue;
            }

            if (AtLineStart() && (AtPageMarker() || AtWord("endstream") || AtWord("endobj"))) break;

            _at++;
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0) return Leaf(PdfKinds.String, start, Roles.Element, _at - start);
        }

        return Leaf(PdfKinds.String, start, Roles.Element, _at - start, "A string ends with ).");
    }

    /// <summary><c>&lt;</c>, hex digits and space, <c>&gt;</c> — or what of it is hex, where something else comes first.</summary>
    private ContentNode Hex()
    {
        var start = _at++;

        while (_at < source.Length && (Uri.IsHexDigit(source[_at]) || IsSpace(source[_at]))) _at++;

        if (_at < source.Length && source[_at] == '>') return Leaf(PdfKinds.Hex, start, Roles.Element, ++_at - start);

        return Leaf(PdfKinds.Hex, start, Roles.Element, _at - start, "A string in hex is hex digits, ended with >.");
    }

    /// <summary>Whether what stands here ends any value being read: the end of the object, the stream or the page it is in.</summary>
    private bool Ends(bool content) =>
        AtPageMarker() || AtWord("endstream") || (!content && (AtWord("endobj") || AtWord("stream") || ObjectAhead()));

    // ── Leaves ──────────────────────────────────────────────────────────────

    /// <summary>A number, wherever one stands; an empty one, saying so, where none does.</summary>
    private ContentNode Number(string role)
    {
        var end = _at < source.Length && Regular(source[_at]) ? WordEnd(_at) : _at;
        return Leaf(Kinds.Number, _at, role, end - _at, end > _at ? null : "A number goes here.");
    }

    private ContentNode Keyword(string word, string role) => Leaf(PdfKinds.Keyword, _at, role, word.Length);

    /// <summary>The space here, if any, and the comments.</summary>
    private void Spaces(List<ContentNode> parts)
    {
        var start = _at;
        while (_at < source.Length && IsSpace(source[_at])) _at++;

        if (_at > start) parts.Add(Leaf(Kinds.Space, start, Roles.Trivia, _at - start, rewound: true));
    }

    /// <summary>
    /// Space and comments standing here, into <paramref name="parts"/>: whether there were any. A line opening a page is no comment,
    /// and is left; one opening what the pages share is its marker, where <paramref name="markers"/>.
    /// </summary>
    private bool Trivia(List<ContentNode> parts, bool markers = false)
    {
        var read = false;

        while (_at < source.Length)
        {
            var c = source[_at];

            if (IsSpace(c))
            {
                var start = _at;
                while (_at < source.Length && IsSpace(source[_at])) _at++;
                parts.Add(Leaf(Kinds.Space, start, Roles.Trivia, _at - start, rewound: true));
                read = true;
                continue;
            }

            if (c != '%' || AtPageMarker()) break;

            var opened = _at;
            var marker = markers && AtLineStart() && At(SharedMarker);
            while (_at < source.Length && source[_at] is not ('\n' or '\r')) _at++;

            parts.Add(marker ? Leaf(PdfKinds.Marker, opened, Roles.Name, _at - opened, rewound: true) : Leaf(Kinds.Comment, opened, Roles.Trivia, _at - opened, rewound: true));
            read = true;
        }

        return read;
    }

    /// <summary>A word that is not PDF here, saying <paramref name="trouble"/> — at least one character, so reading always moves on.</summary>
    private ContentNode Unreadable(int start, int length, string trouble) => Leaf(PdfKinds.Unreadable, start, Roles.Element, length, trouble);

    private ContentNode Unreadable((int Start, int Length) word, string trouble) => Unreadable(word.Start, word.Length, trouble);

    /// <summary>The word here — a run of regular characters, or one other — moved past.</summary>
    private (int Start, int Length) Word()
    {
        var start = _at;
        var end = Regular(source[_at]) ? WordEnd(_at) : _at + 1;
        _at = start;

        return (start, end - start);
    }

    /// <summary>A leaf of the characters from <paramref name="start"/>, reading moved past them.</summary>
    private ContentNode Leaf(string kind, int start, string role, int length = 1, string? trouble = null, bool rewound = false)
    {
        if (!rewound) _at = start + length;
        else length = _at - start;

        return ContentNode.Leaf(kind, source.Substring(start, length), role, trouble, offset: start);
    }

    /// <summary>A leaf of the characters from <paramref name="start"/> to where reading stands.</summary>
    private ContentNode Leaf(string kind, int start, string role) => Leaf(kind, start, role, rewound: true);

    // ── Looking ahead ───────────────────────────────────────────────────────

    /// <summary>Whether <c>N G obj</c> stands here.</summary>
    private bool ObjectAhead() => After(After(After(_at, IsDigits), IsDigits), word => word is "obj") >= 0;

    /// <summary>Whether <c>N G R</c> stands here.</summary>
    private bool ReferenceAhead() => After(After(After(_at, IsDigits), IsDigits), word => word is "R") >= 0;

    /// <summary>
    /// Where the word at <paramref name="at"/>, and the space after it, end where the word is what <paramref name="matches"/> asks —
    /// or -1. Space is required between words; the last word asked for needs none after it.
    /// </summary>
    private int After(int at, Func<string, bool> matches)
    {
        if (at < 0 || at >= source.Length || !Regular(source[at])) return -1;

        var end = WordEnd(at);
        if (!matches(source[at..end])) return -1;

        var next = end;
        while (next < source.Length && IsSpace(source[next])) next++;

        return next > end || next >= source.Length || !Regular(source[next]) ? next : -1;
    }

    private static bool IsDigits(string word) => word.Length > 0 && word.All(char.IsAsciiDigit);

    private bool AtWord(string word) =>
        At(word) && (_at + word.Length >= source.Length || !Regular(source[_at + word.Length]));

    private bool At(string what) => string.CompareOrdinal(source, _at, what, 0, what.Length) == 0;

    private bool AtLineStart() => _at == 0 || source[_at - 1] is '\n' or '\r';

    private bool AtPageMarker() => _at < source.Length && source[_at] == '%' && AtLineStart() && At(PageMarker);

    private int WordEnd(int at)
    {
        while (at < source.Length && Regular(source[at])) at++;
        return at;
    }

    /// <summary>Whether a character is part of a word: neither space nor one of PDF's delimiters.</summary>
    private static bool Regular(char c) => !IsSpace(c) && c is not ('(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%');

    private static bool IsSpace(char c) => c is ' ' or '\n' or '\r' or '\t' or '\f' or '\0';

    /// <summary>Whether a word is a number as PDF writes one: a sign, digits, a point and digits, at least one digit.</summary>
    private static bool IsNumber(ReadOnlySpan<char> word)
    {
        var at = word.Length > 0 && word[0] is '+' or '-' ? 1 : 0;
        var digits = 0;
        var point = false;

        for (; at < word.Length; at++)
        {
            if (char.IsAsciiDigit(word[at])) digits++;
            else if (word[at] == '.' && !point) point = true;
            else return false;
        }

        return digits > 0;
    }
}
