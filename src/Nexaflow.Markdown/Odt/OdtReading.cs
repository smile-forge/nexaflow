using System.Globalization;

using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Odt;

/// <summary>
/// One reading of one OpenDocument's source: the characters walked once, left to right, each element read with what it holds down to its
/// closing tag. See <see cref="OdtParser"/> for what comes out.
///
/// <para>
/// <strong>Every piece is placed in the order it was read</strong> and says where, so the tree prints back as exactly what was written,
/// malformed or not (R5, R6).
/// </para>
/// </summary>
internal sealed class OdtReading(string source)
{
    private readonly string _source = source;
    private int _at;

    /// <summary>The names of the elements open, innermost last — what a closing tag is matched against.</summary>
    private readonly List<string> _open = [];

    /// <summary>The document, read whole.</summary>
    public ContentNode Read()
    {
        var parts = new List<ContentNode>();
        Content(parts);

        // A closing tag that closes nothing open is read as itself and the reading goes on past it, so the content never stops short.
        while (_at < _source.Length)
        {
            parts.Add(Stray());
            Content(parts);
        }

        return new BlockNode(OdtParser.Language, parts, offset: _source.Length > 0 ? 0 : null);
    }

    // ── Content ─────────────────────────────────────────────────────────────

    /// <summary>
    /// What an element holds — or the document does — read into <paramref name="parts"/> up to a closing tag, which is left for whoever
    /// it closes, or the end.
    /// </summary>
    private void Content(List<ContentNode> parts)
    {
        while (_at < _source.Length)
        {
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

            parts.Add(ContentNode.Leaf(OdtKinds.Text, "<", Roles.Element, "A '<' that opens no tag.", _at));
            _at++;
        }
    }

    /// <summary>Characters up to <paramref name="stop"/> or the end: runs of them standing for themselves, and the references among them.</summary>
    private void Characters(List<ContentNode> parts, char stop)
    {
        var start = _at;

        while (_at < _source.Length && _source[_at] != stop)
        {
            if (_source[_at] != '&')
            {
                _at++;
                continue;
            }

            if (_at > start) parts.Add(ContentNode.Leaf(OdtKinds.Text, _source[start.._at], Roles.Element, offset: start));

            parts.Add(Reference());
            start = _at;
        }

        if (_at > start) parts.Add(ContentNode.Leaf(OdtKinds.Text, _source[start.._at], Roles.Element, offset: start));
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
                ContentNode.Leaf(OdtKinds.Text, _source[start.._at], Roles.Name, offset: start),
                ContentNode.Branch(OdtKinds.Reference, [ContentNode.Holding(OdtKinds.Reference, OdtRoles.Spelled, spelled)], Roles.Derived),
            ], Roles.Element, start);
        }

        _at = start + 1;
        return ContentNode.Leaf(OdtKinds.Text, "&", Roles.Element, "An '&' that spells no character: write it as &amp;.", start);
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
            return ContentNode.Leaf(kind, _source[start..], Roles.Element, unclosed, start);
        }

        _at = end + closing.Length;
        return ContentNode.Leaf(kind, _source[start.._at], Roles.Element, offset: start);
    }

    // ── Elements ────────────────────────────────────────────────────────────

    /// <summary>An element at <c>&lt;</c>: its opening tag, and, unless that closes it, what it holds and its closing tag.</summary>
    private ContentNode Element()
    {
        var start = _at;
        var (open, name, empty, closed) = OpeningTag();

        if (empty || !closed) return ContentNode.Branch(OdtKinds.Element, [open], Roles.Element, start);

        var parts = new List<ContentNode> { open };

        _open.Add(name);
        Content(parts);
        _open.RemoveAt(_open.Count - 1);

        // Closed by its own tag; or left open, where the tag here closes something holding it — or the source ends.
        if (Starts("</") && ClosingName() is { } closing && closing == name)
        {
            parts.Add(ClosingTag());
        }
        else
        {
            parts[0] = open.Saying($"<{name}> is never closed.");
        }

        return ContentNode.Branch(OdtKinds.Element, parts, Roles.Element, start);
    }

    /// <summary>
    /// The opening tag at <c>&lt;</c>: its name, its attributes, and whether it closed itself (<c>/&gt;</c>) — or ran out before closing at
    /// all, where it is held as far as it went and says so.
    /// </summary>
    private (ContentNode Tag, string Name, bool Empty, bool Closed) OpeningTag()
    {
        var start = _at;
        var parts = new List<ContentNode> { Mark(1, Roles.Open) };

        var name = Name();
        parts.Add(ContentNode.Leaf(OdtKinds.Name, name, Roles.Name, offset: _at - name.Length));

        while (_at < _source.Length)
        {
            var space = Space();

            if (Starts("/>"))
            {
                if (space is not null) parts.Add(space);
                parts.Add(Mark(2, Roles.Close));
                return (ContentNode.Branch(OdtKinds.Tag, parts, Roles.Open, start), name, true, true);
            }

            if (_at < _source.Length && _source[_at] == '>')
            {
                if (space is not null) parts.Add(space);
                parts.Add(Mark(1, Roles.Close));
                return (ContentNode.Branch(OdtKinds.Tag, parts, Roles.Open, start), name, false, true);
            }

            if (_at < _source.Length && IsNameStart(_source[_at]))
            {
                parts.Add(Attribute(space));
                continue;
            }

            if (space is not null) parts.Add(space);

            // Something no tag holds, before the tag closes: held as written, and the tag ends where it stands.
            if (_at >= _source.Length || _source[_at] == '<') break;

            parts.Add(ContentNode.Leaf(OdtKinds.Text, _source[_at].ToString(), Roles.Trivia, "Nothing in a tag can be written here.", _at));
            _at++;
        }

        var tag = ContentNode.Branch(OdtKinds.Tag, parts, Roles.Open, start).Saying($"<{name} is never finished.");
        return (tag, name, false, false);
    }

    /// <summary>An attribute: <paramref name="before"/> it, its name, its sign and its quoted value — as far as it was written.</summary>
    private ContentNode Attribute(ContentNode? before)
    {
        var start = before?.Offset ?? _at;
        var parts = new List<ContentNode>();
        if (before is not null) parts.Add(before);

        var name = Name();
        parts.Add(ContentNode.Leaf(OdtKinds.Name, name, Roles.Name, offset: _at - name.Length));

        if (Space() is { } gap) parts.Add(gap);

        if (_at >= _source.Length || _source[_at] != '=')
            return ContentNode.Branch(OdtKinds.Attribute, parts, Roles.Element, start).Saying($"{name} has no value.");

        parts.Add(Mark(1, Roles.Separator));
        if (Space() is { } after) parts.Add(after);

        if (_at >= _source.Length || _source[_at] is not ('"' or '\''))
            return ContentNode.Branch(OdtKinds.Attribute, parts, Roles.Element, start).Saying($"{name}'s value is not in quotes.");

        var quote = _source[_at];
        parts.Add(Mark(1, Roles.Open));

        var value = new List<ContentNode>();
        var valueStart = _at;
        Characters(value, quote);
        parts.Add(ContentNode.Branch(OdtKinds.Value, value, Roles.Body, valueStart));

        if (_at < _source.Length) parts.Add(Mark(1, Roles.Close));
        else return ContentNode.Branch(OdtKinds.Attribute, parts, Roles.Element, start).Saying($"{name}'s value is never closed.");

        return ContentNode.Branch(OdtKinds.Attribute, parts, Roles.Element, start);
    }

    /// <summary>The closing tag at <c>&lt;/</c>.</summary>
    private ContentNode ClosingTag()
    {
        var start = _at;
        var parts = new List<ContentNode> { Mark(2, Roles.Open) };

        var name = Name();
        parts.Add(ContentNode.Leaf(OdtKinds.Name, name, Roles.Name, offset: _at - name.Length));

        if (Space() is { } space) parts.Add(space);

        if (_at < _source.Length && _source[_at] == '>')
        {
            parts.Add(Mark(1, Roles.Close));
            return ContentNode.Branch(OdtKinds.Tag, parts, Roles.Close, start);
        }

        return ContentNode.Branch(OdtKinds.Tag, parts, Roles.Close, start).Saying($"</{name} is never finished.");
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

        return ContentNode.Leaf(OdtKinds.Mark, _source[start.._at], role, offset: start);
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

        return _at > start ? ContentNode.Leaf(Kinds.Space, _source[start.._at], Roles.Trivia, offset: start) : null;
    }

    private static bool IsNameStart(char c) => char.IsLetter(c) || c is '_' or ':';

    private static bool IsNameCharacter(char c) => char.IsLetterOrDigit(c) || c is '_' or ':' or '-' or '.' || c == '·';
}
