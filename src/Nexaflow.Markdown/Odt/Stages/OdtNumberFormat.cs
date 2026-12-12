using System.Globalization;
using System.Text;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// A number as an OpenDocument number format writes it — <c>1</c>, <c>001</c>, <c>a</c>, <c>A</c>, <c>i</c>, <c>I</c> — as a list's labels and a
/// note's citations are numbered.
/// </summary>
internal static class OdtNumberFormat
{
    /// <summary><paramref name="number"/> as a number format writes it: <c>1</c>, <c>01</c>, <c>a</c>, <c>A</c>, <c>i</c>, <c>I</c> — or nothing for none.</summary>
    internal static string Formatted(int number, string format, bool sync)
    {
        if (format.Length == 0) return string.Empty;

        return format[0] switch
        {
            'a' => Lettered(number, sync),
            'A' => Lettered(number, sync).ToUpperInvariant(),
            'i' => Roman(number).ToLowerInvariant(),
            'I' => Roman(number),
            // 01, 001: as many places as the format writes, the number padded with noughts to them.
            '0' => number.ToString(CultureInfo.InvariantCulture).PadLeft(format.TakeWhile(char.IsAsciiDigit).Count(), '0'),
            _ => number.ToString(CultureInfo.InvariantCulture),
        };
    }

    /// <summary>a, b … z, then aa, ab … — or, kept in sync, aa, bb … zz, aaa.</summary>
    private static string Lettered(int number, bool sync)
    {
        if (number < 1) return number.ToString(CultureInfo.InvariantCulture);

        if (sync) return new string((char)('a' + ((number - 1) % 26)), ((number - 1) / 26) + 1);

        var said = string.Empty;
        for (var left = number; left > 0; left = (left - 1) / 26) said = (char)('a' + ((left - 1) % 26)) + said;

        return said;
    }

    private static readonly (int Worth, string Sign)[] Numerals =
    [
        (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"),
        (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I"),
    ];

    private static string Roman(int number)
    {
        if (number is < 1 or > 3999) return number.ToString(CultureInfo.InvariantCulture);

        var said = new StringBuilder();
        var left = number;

        foreach (var (worth, sign) in Numerals)
            while (left >= worth)
            {
                said.Append(sign);
                left -= worth;
            }

        return said.ToString();
    }
}
