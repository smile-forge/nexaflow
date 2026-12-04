using System.Globalization;
using System.Text;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>Values as PDF spells them, for what an edit writes into a PDF's text.</summary>
internal static class PdfWritten
{
    /// <summary>The characters a name spells <c>#xx</c>: PDF's delimiters, and the number sign itself.</summary>
    private const string Delimiters = "()<>[]{}/%#";

    /// <summary><c>7 0 R</c>.</summary>
    public static string Reference(long number) => number.ToString(CultureInfo.InvariantCulture) + " 0 R";

    /// <summary>A number: a whole one without a point, any other to a millionth, never with an exponent.</summary>
    public static string Number(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return "0";

        var rounded = Math.Round(value, 6);
        var said = rounded == Math.Floor(rounded) && Math.Abs(rounded) < 1e15
            ? ((long)rounded).ToString(CultureInfo.InvariantCulture)
            : rounded.ToString("0.######", CultureInfo.InvariantCulture);

        return said == "-0" ? "0" : said;
    }

    /// <summary><c>/Name</c>, its bytes outside the printable ones and PDF's delimiters spelled <c>#xx</c>.</summary>
    public static string Name(string name)
    {
        var text = new StringBuilder("/");
        foreach (var b in Encoding.UTF8.GetBytes(name))
        {
            if (b is < 0x21 or > 0x7E || Delimiters.Contains((char)b)) text.Append('#').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            else text.Append((char)b);
        }

        return text.ToString();
    }

    /// <summary>A text string (7.9.2.2): literal where every character is one byte, UTF-16 with its mark, in hex, otherwise.</summary>
    public static string Text(string text)
    {
        if (text.All(static character => character <= 'ÿ'))
        {
            var literal = new StringBuilder("(");
            foreach (var character in text)
                literal.Append(character switch { '(' => "\\(", ')' => "\\)", '\\' => "\\\\", '\r' => "\\r", '\n' => "\\n", _ => character.ToString() });
            return literal.Append(')').ToString();
        }

        return "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text)) + ">";
    }

    /// <summary><paramref name="name"/> made apart from every name in <paramref name="taken"/> — itself where it is not one, else with <c>_2</c>, <c>_3</c> and on — and taken.</summary>
    public static string Apart(string name, ISet<string> taken)
    {
        if (taken.Add(name)) return name;

        for (var suffix = 2; ; suffix++)
            if (taken.Add(name + "_" + suffix.ToString(CultureInfo.InvariantCulture)))
                return name + "_" + suffix.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary><c>[a b c]</c>.</summary>
    public static string Array(IEnumerable<string> items) => "[" + string.Join(' ', items) + "]";

    /// <summary><c>&lt;&lt; /Key value … &gt;&gt;</c>.</summary>
    public static string Dictionary(IEnumerable<(string Key, string Value)> entries) =>
        "<<" + string.Concat(entries.Select(static entry => " " + Name(entry.Key) + " " + entry.Value)) + " >>";

    /// <summary>
    /// An object as a PDF's text writes it: <c>N 0 obj</c>, its value, any stream of operators after it, <c>endobj</c> — each on a line
    /// of its own.
    /// </summary>
    public static string Object(long number, string body, string? stream) =>
        number.ToString(CultureInfo.InvariantCulture) + " 0 obj\n" + body
        + (stream is null ? string.Empty : "\nstream\n" + stream + "\nendstream")
        + "\nendobj\n";

    /// <summary>The line opening page <paramref name="number"/>, counted from one, without its line end.</summary>
    public static string PageMarker(int number) => PdfParsing.PageMarker + number.ToString(CultureInfo.InvariantCulture);
}

/// <summary>A dictionary of a PDF's text written again with some of its entries given other values.</summary>
internal static class PdfDictionaryText
{
    /// <summary>
    /// <paramref name="dictionary"/> as it is written, each key <paramref name="sets"/> names given its value there — written over the
    /// value where the dictionary says the key, the entry taken out where the value is null, added before the dictionary closes where
    /// it does not say it.
    /// </summary>
    /// <exception cref="ArgumentException"><paramref name="dictionary"/> is no dictionary.</exception>
    public static string With(ContentNode dictionary, IReadOnlyDictionary<string, string?> sets)
    {
        if (dictionary.Kind != PdfKinds.Dictionary) throw new ArgumentException("Entries are set in a dictionary.", nameof(dictionary));

        var text = new StringBuilder();
        var said = new HashSet<string>(StringComparer.Ordinal);
        ContentNode? close = null;

        foreach (var part in dictionary.Children)
        {
            if (part.Role == Roles.Close)
            {
                close = part;
                continue;
            }

            if (part.Kind == PdfKinds.Entry && PdfValues.Name(part.Part(PdfRoles.Key)) is { } key && sets.TryGetValue(key, out var value))
            {
                if (!said.Add(key) || value is null)
                {
                    while (text.Length > 2 && char.IsWhiteSpace(text[^1])) text.Length--;
                    continue;
                }

                text.Append(part.Part(PdfRoles.Key)!.Print()).Append(' ').Append(value);
                continue;
            }

            text.Append(part.Print());
        }

        foreach (var (key, value) in sets)
            if (value is not null && !said.Contains(key))
            {
                if (text.Length > 0 && !char.IsWhiteSpace(text[^1])) text.Append(' ');
                text.Append(PdfWritten.Name(key)).Append(' ').Append(value);
            }

        if (text.Length > 0 && !char.IsWhiteSpace(text[^1])) text.Append(' ');
        text.Append(close?.Print() ?? ">>");
        return text.ToString();
    }
}
