using System.Globalization;
using System.Text;
using UglyToad.PdfPig.Tokens;

namespace Nexaflow.IO.Documents.Pdf;

/// <summary>
/// PDF's own syntax for a value read from a document (ISO 32000-1, 7.3): written so it reads back as the same value, a
/// character to each byte.
/// </summary>
public static class PdfSyntax
{
    /// <summary>Writes <paramref name="token"/> onto <paramref name="text"/>.</summary>
    public static void Write(IToken token, StringBuilder text)
    {
        switch (token)
        {
            case NameToken name:
                Name(name.Data, text);
                break;

            case NumericToken number:
                text.Append(Number(number.Data));
                break;

            case StringToken literal:
                Literal(literal.Bytes, text);
                break;

            case HexToken hex:
                text.Append('<');
                foreach (var b in hex.Bytes) text.Append(b.ToString("X2", CultureInfo.InvariantCulture));
                text.Append('>');
                break;

            case BooleanToken flag:
                text.Append(flag.Data ? "true" : "false");
                break;

            case IndirectReferenceToken reference:
                text.Append(reference.Data.ObjectNumber.ToString(CultureInfo.InvariantCulture)).Append(' ')
                    .Append(reference.Data.Generation.ToString(CultureInfo.InvariantCulture)).Append(" R");
                break;

            case ArrayToken array:
                text.Append('[');
                for (var at = 0; at < array.Data.Count; at++)
                {
                    if (at > 0) text.Append(' ');
                    Write(array.Data[at], text);
                }

                text.Append(']');
                break;

            case DictionaryToken dictionary:
                text.Append("<<");
                foreach (var (key, value) in dictionary.Data)
                {
                    text.Append(' ');
                    Name(key, text);
                    text.Append(' ');
                    Write(value, text);
                }

                text.Append(" >>");
                break;

            case StreamToken stream:
                Write(stream.StreamDictionary, text);
                break;

            default:
                text.Append("null");
                break;
        }
    }

    /// <summary>A number as PDF writes one: whole where it is whole, and never in exponent form, which PDF has none of.</summary>
    public static string Number(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return "0";
        if (value == Math.Floor(value) && Math.Abs(value) < 1e15) return ((long)value).ToString(CultureInfo.InvariantCulture);

        return value.ToString("0.##########", CultureInfo.InvariantCulture);
    }

    /// <summary>A name: <c>/</c>, then its characters, any outside the printable ones or that delimit spelled <c>#xx</c>.</summary>
    private static void Name(string name, StringBuilder text)
    {
        text.Append('/');
        foreach (var b in Encoding.UTF8.GetBytes(name))
        {
            if (b is < 0x21 or > 0x7E or (byte)'#' or (byte)'/' or (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']'
                or (byte)'{' or (byte)'}' or (byte)'%')
                text.Append('#').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            else
                text.Append((char)b);
        }
    }

    /// <summary>A string in brackets, its brackets, backslashes and line ends escaped so it reads back byte for byte.</summary>
    private static void Literal(ReadOnlySpan<byte> bytes, StringBuilder text)
    {
        text.Append('(');
        foreach (var b in bytes)
        {
            switch (b)
            {
                case (byte)'(' or (byte)')' or (byte)'\\':
                    text.Append('\\').Append((char)b);
                    break;
                case (byte)'\r':
                    text.Append("\\r");
                    break;
                case (byte)'\n':
                    text.Append("\\n");
                    break;
                default:
                    text.Append((char)b);
                    break;
            }
        }

        text.Append(')');
    }
}
