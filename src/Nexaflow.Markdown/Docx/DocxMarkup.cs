using System.Globalization;
using System.Text;

namespace Nexaflow.Markdown.Docx;

/// <summary>
/// How markup is spelled, both ways — the parser's half of it that is read on demand rather than at every tag: what a tag says its
/// element is called and what its attributes say, what a reference to a character stands for, and how words and values are written
/// so that markup reads them back as they were meant (<see cref="Escaped"/>). Nothing outside the docx parser and its spelling composes
/// or reads markup.
/// </summary>
public static class DocxMarkup
{
    /// <summary>Whether <paramref name="c"/> may stand in a name — an element's, an attribute's, a reference's.</summary>
    public static bool IsNameCharacter(char c) =>
        char.IsLetterOrDigit(c) || c is ':' or '_' or '-' or '.' || (c >= 0xB7 && c != '\u00D7' && c != '\u00F7' && !char.IsWhiteSpace(c));

    /// <summary>The name a tag gives its element as written — prefix and all, <c>w:p</c> — read from the tag's text.</summary>
    public static string NameOf(string tag)
    {
        var start = tag.StartsWith("</", StringComparison.Ordinal) ? 2 : 1;
        var end = start;
        while (end < tag.Length && IsNameCharacter(tag[end])) end++;

        return tag.Substring(start, end - start);
    }

    /// <summary>
    /// The attributes a start tag writes, in the order it writes them: each name as written and its value as meant, its references read.
    /// What does not read as an attribute is passed over.
    /// </summary>
    public static IReadOnlyList<(string Name, string Value)> AttributesOf(string tag)
    {
        var start = tag.StartsWith("</", StringComparison.Ordinal) ? 2 : 1;
        var at = start;
        while (at < tag.Length && IsNameCharacter(tag[at])) at++;

        List<(string, string)>? attributes = null;
        while (at < tag.Length)
        {
            while (at < tag.Length && char.IsWhiteSpace(tag[at])) at++;

            var name = at;
            while (at < tag.Length && IsNameCharacter(tag[at])) at++;
            if (at == name) { at++; continue; }

            var named = tag.Substring(name, at - name);
            while (at < tag.Length && char.IsWhiteSpace(tag[at])) at++;
            if (at >= tag.Length || tag[at] != '=') continue;

            at++;
            while (at < tag.Length && char.IsWhiteSpace(tag[at])) at++;
            if (at >= tag.Length || tag[at] is not ('"' or '\'')) continue;

            var quote = tag[at++];
            var value = at;
            while (at < tag.Length && tag[at] != quote) at++;

            (attributes ??= []).Add((named, Unescaped(tag.AsSpan(value, at - value))));
            at++;
        }

        return attributes ?? (IReadOnlyList<(string, string)>)[];
    }

    /// <summary>Characters as markup means them: every reference to a character read as the character.</summary>
    public static string Unescaped(ReadOnlySpan<char> written)
    {
        if (written.IndexOf('&') < 0) return written.ToString();

        var text = new StringBuilder(written.Length);
        for (var at = 0; at < written.Length; at++)
        {
            if (written[at] == '&')
            {
                var close = written[at..].IndexOf(';');
                if (close > 0 && Decoded(written.Slice(at, close + 1)) is { } decoded)
                {
                    text.Append(decoded);
                    at += close;
                    continue;
                }
            }

            text.Append(written[at]);
        }

        return text.ToString();
    }

    /// <summary>What a reference — <c>&amp;amp;</c>, <c>&amp;#233;</c>, <c>&amp;#xE9;</c> — stands for, or null where it names nothing.</summary>
    public static string? Decoded(ReadOnlySpan<char> reference)
    {
        if (reference.Length < 3 || reference[0] != '&' || reference[^1] != ';') return null;

        var inside = reference[1..^1];
        if (inside.Length > 1 && inside[0] == '#')
        {
            var number = inside[1..];
            var hex = number.Length > 1 && number[0] is 'x' or 'X';
            if (!int.TryParse(hex ? number[1..] : number, hex ? NumberStyles.AllowHexSpecifier : NumberStyles.None, CultureInfo.InvariantCulture, out var code)) return null;
            if (code is < 1 or > 0x10FFFF || code is >= 0xD800 and <= 0xDFFF) return null;

            return char.ConvertFromUtf32(code);
        }

        return inside switch
        {
            "amp" => "&",
            "lt" => "<",
            "gt" => ">",
            "quot" => "\"",
            "apos" => "'",
            _ => null,
        };
    }

    /// <summary>
    /// <paramref name="words"/> as markup writes them between tags, or in a value quoted with double quotes where
    /// <paramref name="inValue"/>: the characters markup gives a meaning written as references to them, and a character markup cannot hold
    /// at all left out.
    /// </summary>
    public static string Escaped(string words, bool inValue = false)
    {
        StringBuilder? text = null;
        for (var at = 0; at < words.Length; at++)
        {
            var c = words[at];
            var spelled = c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '"' when inValue => "&quot;",
                '\t' or '\n' or '\r' when inValue => $"&#{(int)c};",
                < ' ' when c is not ('\t' or '\n' or '\r') => string.Empty,
                '\uFFFE' or '\uFFFF' => string.Empty,
                _ => null,
            };

            if (spelled is null)
            {
                text?.Append(c);
                continue;
            }

            text ??= new StringBuilder(words, 0, at, words.Length + 16);
            text.Append(spelled);
        }

        return text?.ToString() ?? words;
    }
}

/// <summary>
/// The line a package's text names each of its parts with (<see cref="DocxParser"/>), and what it says of how the part's bytes are
/// written — what unpacking a package writes and packing it reads back.
/// </summary>
public static class DocxPackageText
{
    /// <summary>What opens the line naming a part.</summary>
    public const string Opening = "<?docx-part ";

    /// <summary>What closes it.</summary>
    public const string Closing = "?>";

    /// <summary>
    /// The line naming the part <paramref name="name"/>, written as <paramref name="bytes"/> says — with the line end that parts it from the
    /// part before, unless it is the <paramref name="first"/>.
    /// </summary>
    public static string Header(string name, DocxPartBytes bytes, bool first)
    {
        var line = new StringBuilder(name.Length + 24);
        if (!first) line.Append('\n');
        line.Append(Opening).Append(name);
        if (bytes.HasFlag(DocxPartBytes.Utf16)) line.Append(bytes.HasFlag(DocxPartBytes.BigEndian) ? " utf-16be" : " utf-16");
        if (bytes.HasFlag(DocxPartBytes.Mark)) line.Append(" bom");

        return line.Append(Closing).Append('\n').ToString();
    }

    /// <summary>How the flags a part's line writes (<see cref="DocxKinds.PartFlags"/>) say its bytes are written.</summary>
    public static DocxPartBytes BytesOf(string? flags)
    {
        var bytes = DocxPartBytes.Utf8;
        foreach (var flag in (flags ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries))
            bytes |= flag switch
            {
                "bom" => DocxPartBytes.Mark,
                "utf-16" => DocxPartBytes.Utf16,
                "utf-16be" => DocxPartBytes.Utf16 | DocxPartBytes.BigEndian,
                _ => DocxPartBytes.Utf8,
            };

        return bytes;
    }
}

/// <summary>How the bytes of a part held as text are written in the package.</summary>
[Flags]
public enum DocxPartBytes
{
    /// <summary>UTF-8, with no mark before it.</summary>
    Utf8 = 0,

    /// <summary>With the mark saying the encoding before it.</summary>
    Mark = 1,

    /// <summary>UTF-16.</summary>
    Utf16 = 2,

    /// <summary>With the larger byte of each pair first.</summary>
    BigEndian = 4,
}
