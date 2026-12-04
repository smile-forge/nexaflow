using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf;

/// <summary>What the values a PDF's text holds mean: numbers, names, strings, arrays and dictionaries read off the tree the parser made.</summary>
public static class PdfValues
{
    /// <summary>The value an object holds, or the value an entry gives; any other value as it is.</summary>
    public static ContentNode? Held(ContentNode? node) => node?.Kind switch
    {
        PdfKinds.Object => node.Part(Roles.Body),
        PdfKinds.Entry => node.Part(PdfRoles.Value),
        _ => node,
    };

    /// <summary>The number a value is, or null.</summary>
    public static double? Number(ContentNode? value) =>
        value is { Kind: Kinds.Number, Trouble: null } && double.TryParse(value.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : value is { Kind: Kinds.Number } ? Lenient(value.Text) : null;

    /// <summary>The name a value is, its <c>#xx</c> spellings read, without its slash; or null.</summary>
    public static string? Name(ContentNode? value)
    {
        if (value is not { Kind: PdfKinds.Name }) return null;

        var written = value.Text.AsSpan(1);
        if (written.IndexOf('#') < 0) return written.ToString();

        var bytes = new List<byte>(written.Length);
        for (var at = 0; at < written.Length; at++)
        {
            if (written[at] == '#' && at + 2 < written.Length
                && byte.TryParse(written.Slice(at + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            {
                bytes.Add(b);
                at += 2;
            }
            else
            {
                bytes.Add((byte)written[at]);
            }
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }

    /// <summary>Whether a value is <c>true</c>, <c>false</c>, or neither.</summary>
    public static bool? Boolean(ContentNode? value) => value is { Kind: PdfKinds.Boolean } ? value.Text == "true" : null;

    /// <summary>The object a reference names, or null.</summary>
    public static long? Reference(ContentNode? value) =>
        value is { Kind: PdfKinds.Reference } && long.TryParse(value.Part(PdfRoles.ObjectNumber)?.Text, out var number) ? number : null;

    /// <summary>The values an array holds, in order — none for anything but an array.</summary>
    public static IEnumerable<ContentNode> Items(ContentNode? array) =>
        array is { Kind: PdfKinds.Array }
            ? array.Children.Where(static part => part.Role is not (Roles.Trivia or Roles.Open or Roles.Close) && part.Kind != PdfKinds.Unreadable)
            : [];

    /// <summary>The numbers an array holds, where every value in it is one; null otherwise.</summary>
    public static double[]? Numbers(ContentNode? array)
    {
        if (array is not { Kind: PdfKinds.Array }) return null;

        var numbers = new List<double>();
        foreach (var item in Items(array))
        {
            if (Number(item) is not { } number) return null;
            numbers.Add(number);
        }

        return [.. numbers];
    }

    /// <summary>Every entry of a dictionary that has a value, by its key — the first where a key is written twice.</summary>
    public static IEnumerable<(string Key, ContentNode Value)> Entries(ContentNode? dictionary)
    {
        if (dictionary is not { Kind: PdfKinds.Dictionary }) yield break;

        foreach (var entry in dictionary.Children)
            if (entry.Kind == PdfKinds.Entry && Name(entry.Part(PdfRoles.Key)) is { } key && entry.Part(PdfRoles.Value) is { } value)
                yield return (key, value);
    }

    /// <summary>
    /// How many entries a dictionary may hold and still be looked through, key by key, for each one asked for. One holding more — a
    /// page's marked-content properties, a document's named destinations — is asked for its keys over and over, so it is keyed once.
    /// </summary>
    private const int LookedThrough = 12;

    /// <summary>The entries of each dictionary of more than <see cref="LookedThrough"/> asked for, by key — the first, where a key is said
    /// twice. A dictionary read is never changed, so its keys hold for as long as it is kept.</summary>
    private static readonly ConditionalWeakTable<ContentNode, Dictionary<string, ContentNode>> Keyed = new();

    /// <summary>Whether <paramref name="name"/> is the name <paramref name="key"/>, read without spelling it out where it escapes nothing.</summary>
    private static bool IsNamed(ContentNode? name, string key)
    {
        if (name is not { Kind: PdfKinds.Name }) return false;

        var written = name.Text.AsSpan(1);
        return written.IndexOf('#') < 0 ? written.SequenceEqual(key) : Name(name) == key;
    }

    /// <summary>The value a dictionary gives <paramref name="key"/>, or null.</summary>
    public static ContentNode? Entry(ContentNode? dictionary, string key)
    {
        if (dictionary is not { Kind: PdfKinds.Dictionary }) return null;

        if (dictionary.Children.Count > LookedThrough)
            return Keyed.GetValue(dictionary, static said =>
            {
                var keyed = new Dictionary<string, ContentNode>(StringComparer.Ordinal);
                foreach (var (name, value) in Entries(said)) keyed.TryAdd(name, value);
                return keyed;
            }).GetValueOrDefault(key);

        foreach (var entry in dictionary.Children)
            if (entry.Kind == PdfKinds.Entry && IsNamed(entry.Part(PdfRoles.Key), key) && entry.Part(PdfRoles.Value) is { } value)
                return value;

        return null;
    }

    /// <summary>
    /// The bytes a string means: a literal string's characters with its escapes read (7.3.4.2) — a line end inside it one line
    /// feed, one after a backslash nothing — or a hex string's digits, a last digit alone read as followed by a zero.
    /// </summary>
    public static byte[] Bytes(ContentNode? value)
    {
        if (value is null) return [];

        var text = value.Text;
        return value.Kind switch
        {
            PdfKinds.String => Literal(text),
            PdfKinds.Hex => Hex(text),
            _ => [],
        };
    }

    /// <summary>
    /// Where in a string's characters each of the bytes it means was written: the character each byte starts at, counted from the
    /// string's opening bracket — and, one past the last byte, where the string's closing bracket is.
    /// </summary>
    public static int[] Spelled(ContentNode? value)
    {
        if (value is null) return [0];

        var text = value.Text;
        var starts = new List<int>();

        if (value.Kind == PdfKinds.Hex)
        {
            var digits = 0;
            for (var at = 1; at < text.Length && text[at] != '>'; at++)
            {
                if (!Uri.IsHexDigit(text[at])) continue;
                if (digits++ % 2 == 0) starts.Add(at);
            }

            starts.Add(Math.Max(1, text.Length - 1));
            return [.. starts];
        }

        Literal(text, starts);
        starts.Add(Math.Max(1, text.Length - (text.EndsWith(')') ? 1 : 0)));

        return [.. starts];
    }

    private static byte[] Literal(string text) => Literal(text, null);

    private static byte[] Literal(string text, List<int>? starts)
    {
        var bytes = new List<byte>(text.Length);
        var end = text.Length;
        if (end >= 2 && text[^1] == ')') end--;

        for (var at = 1; at < end; at++)
        {
            var c = text[at];
            var start = at;

            if (c == '\r')
            {
                if (at + 1 < end && text[at + 1] == '\n') at++;
                Add((byte)'\n');
                continue;
            }

            if (c != '\\')
            {
                Add((byte)c);
                continue;
            }

            if (++at >= end) break;

            switch (text[at])
            {
                case 'n': Add((byte)'\n'); break;
                case 'r': Add((byte)'\r'); break;
                case 't': Add((byte)'\t'); break;
                case 'b': Add(8); break;
                case 'f': Add(12); break;
                case '\r':
                    if (at + 1 < end && text[at + 1] == '\n') at++;
                    break;
                case '\n':
                    break;
                case >= '0' and <= '7':
                    var octal = 0;
                    var read = 0;
                    while (read < 3 && at < end && text[at] is >= '0' and <= '7')
                    {
                        octal = (octal * 8) + (text[at] - '0');
                        at++;
                        read++;
                    }

                    at--;
                    Add((byte)(octal & 0xFF));
                    break;
                default:
                    Add((byte)text[at]);
                    break;
            }

            void Add(byte b)
            {
                bytes.Add(b);
                starts?.Add(start);
            }
        }

        return [.. bytes];
    }

    private static byte[] Hex(string text)
    {
        var bytes = new List<byte>(text.Length / 2);
        var high = -1;

        foreach (var c in text.AsSpan(1))
        {
            if (c == '>') break;
            if (!Uri.IsHexDigit(c)) continue;

            var digit = Convert.ToInt32(c.ToString(), 16);
            if (high < 0) high = digit;
            else
            {
                bytes.Add((byte)((high << 4) | digit));
                high = -1;
            }
        }

        if (high >= 0) bytes.Add((byte)(high << 4));

        return [.. bytes];
    }

    /// <summary>A number some writer spelled oddly — <c>--5</c>, <c>1.2.3</c> — read as far as it reads, as readers do.</summary>
    private static double? Lenient(string text)
    {
        var at = 0;
        var negative = false;
        while (at < text.Length && text[at] is '+' or '-') negative ^= text[at++] == '-';

        var end = at;
        var point = false;
        while (end < text.Length && (char.IsAsciiDigit(text[end]) || (text[end] == '.' && !point)))
        {
            point |= text[end] == '.';
            end++;
        }

        return end > at && double.TryParse(text.AsSpan(at, end - at), NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? negative ? -number : number
            : null;
    }

    /// <summary>What a text string (7.9.2.2) says, or null for a value that is no string.</summary>
    public static string? Text(ContentNode? value) => value?.Kind is PdfKinds.String or PdfKinds.Hex ? TextOf(Bytes(value)) : null;

    /// <summary>What the bytes of a text string say: UTF-16 or UTF-8 where they open with the mark of one, otherwise a character a byte.</summary>
    public static string TextOf(byte[] bytes)
    {
        if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xEF, 0xBB, 0xBF, ..]) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

        return Encoding.Latin1.GetString(bytes);
    }
}
