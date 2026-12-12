using System.Globalization;
using System.Text;

namespace Nexaflow.Markdown.Docx.Charts;

/// <summary>
/// A number written as a spreadsheet's number format says (ISO/IEC 29500-1 18.8.31, what a chart's <c>formatCode</c> holds): <c>General</c>;
/// digits, decimals, thousands apart, scaled by thousands; a percentage; a number in scientific notation; a fraction; a date or a time;
/// with words of its own, and a section each for what is above nought, below it, and nought itself.
/// </summary>
internal static class ChartNumberFormat
{
    /// <summary>The format a number takes where none is written.</summary>
    public const string General = "General";

    /// <summary><paramref name="value"/> written as <paramref name="code"/> says; a date counted from 1904 where <paramref name="date1904"/>.</summary>
    public static string Format(double value, string? code, bool date1904 = false)
    {
        if (double.IsNaN(value) || double.IsInfinity(value)) return "#NUM!";
        if (string.IsNullOrWhiteSpace(code) || code.Equals(General, StringComparison.OrdinalIgnoreCase)) return Generally(value);

        var sections = Sections(code).Select(Cleaned).ToList();
        string section;
        bool signed;

        if (sections.Any(written => written.Condition is not null))
        {
            // Sections with conditions: the first whose condition the number meets, else the first with none. A section for numbers below
            // a bound writes their sign itself.
            var met = sections.FindIndex(written => written.Condition is { } condition && Meets(value, condition));
            if (met < 0) met = sections.FindIndex(written => written.Condition is null);
            if (met < 0) return Generally(value);

            section = sections[met].Text;
            var condition = sections[met].Condition;
            signed = value < 0 && (condition is null || !condition.StartsWith('<'));
        }
        else if (sections.Count == 1) (section, signed) = (sections[0].Text, value < 0);
        else
        {
            // Two sections: the first for nought and above, the second below; three: nought its own.
            section = value > 0 || (value == 0 && sections.Count == 2) ? sections[0].Text : value < 0 ? sections[1].Text : sections[2].Text;
            signed = false;
        }

        if (section.Trim().Equals(General, StringComparison.OrdinalIgnoreCase)) return (signed ? "-" : string.Empty) + Generally(Math.Abs(value));
        if (IsDate(section)) return Dated(value, section, date1904);

        var written = Numbered(Math.Abs(value), section);
        return signed && HasDigits(written) ? "-" + written : written;
    }

    /// <summary>Whether <paramref name="value"/> meets <paramref name="condition"/> (<c>&gt;100</c>, <c>&lt;=0</c>, <c>=1</c>, <c>&lt;&gt;0</c>).</summary>
    private static bool Meets(double value, string condition)
    {
        var length = condition.StartsWith("<=") || condition.StartsWith(">=") || condition.StartsWith("<>") ? 2 : 1;
        if (!double.TryParse(condition[length..], NumberStyles.Float, CultureInfo.InvariantCulture, out var bound)) return false;

        return condition[..length] switch
        {
            "<" => value < bound,
            "<=" => value <= bound,
            ">" => value > bound,
            ">=" => value >= bound,
            "<>" => value != bound,
            _ => value == bound,
        };
    }
    /// <summary>A number as <c>General</c> writes it: as few digits as say it, up to ten of them, and scientific where it is too big or too small for that.</summary>
    public static string Generally(double value)
    {
        if (value == 0) return "0";

        var magnitude = Math.Abs(value);
        if (magnitude >= 1e11 || magnitude < 1e-9)
            return value.ToString("0.#####E+00", CultureInfo.InvariantCulture);

        // Ten significant digits, the trailing noughts of a fraction dropped.
        var digits = Math.Max(0, 10 - (int)Math.Floor(Math.Log10(magnitude)) - 1);
        return Math.Round(value, Math.Min(digits, 15)).ToString("0.##########", CultureInfo.InvariantCulture);
    }

    /// <summary>A format's sections, apart at every <c>;</c> not quoted, escaped or bracketed.</summary>
    private static List<string> Sections(string code)
    {
        var sections = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var bracketed = false;

        for (var at = 0; at < code.Length; at++)
        {
            var c = code[at];
            if (c == '\\' && at + 1 < code.Length && !quoted)
            {
                current.Append(c).Append(code[++at]);
                continue;
            }

            if (c == '"' && !bracketed) quoted = !quoted;
            else if (c == '[' && !quoted) bracketed = true;
            else if (c == ']' && !quoted) bracketed = false;
            else if (c == ';' && !quoted && !bracketed)
            {
                sections.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(c);
        }

        sections.Add(current.ToString());
        return sections.Count > 4 ? sections.GetRange(0, 4) : sections;
    }

    /// <summary>A section with its colour and condition taken off (<c>[Red]</c>, <c>[&gt;100]</c>) and its condition said apart, its currency's symbol kept (<c>[$€-409]</c>).</summary>
    private static (string Text, string? Condition) Cleaned(string section)
    {
        if (!section.Contains('[')) return (section, null);

        string? condition = null;
        var kept = new StringBuilder(section.Length);
        var quoted = false;
        for (var at = 0; at < section.Length; at++)
        {
            var c = section[at];
            if (c == '"') quoted = !quoted;

            if (c != '[' || quoted)
            {
                kept.Append(c);
                continue;
            }

            var close = section.IndexOf(']', at);
            if (close < 0)
            {
                kept.Append(section, at, section.Length - at);
                break;
            }

            var inside = section[(at + 1)..close];
            if (inside.StartsWith('$'))
            {
                // A currency: its symbol, before the locale it is written for.
                var dash = inside.IndexOf('-');
                kept.Append('"').Append(dash < 0 ? inside[1..] : inside[1..dash]).Append('"');
            }
            else if (inside.ToLowerInvariant() is "h" or "hh" or "m" or "mm" or "s" or "ss") kept.Append('[').Append(inside).Append(']');
            else if (inside.Length > 0 && inside[0] is '<' or '>' or '=') condition = inside;

            at = close;
        }

        return (kept.ToString(), condition);
    }
    /// <summary>Whether a section writes a date or a time — a <c>y</c>, <c>m</c>, <c>d</c>, <c>h</c> or <c>s</c> not quoted, and no digit of a number.</summary>
    private static bool IsDate(string section)
    {
        var quoted = false;
        var date = false;
        for (var at = 0; at < section.Length; at++)
        {
            var c = section[at];
            if (c == '\\') { at++; continue; }
            if (c == '"') { quoted = !quoted; continue; }
            if (quoted) continue;

            switch (char.ToLowerInvariant(c))
            {
                case 'y' or 'd' or 'h' or 's' or 'm': date = true; break;
                case '0' or '#' or '?': if (!date) return false; break;
                case 'e' when !date: return false;
            }
        }

        return date;
    }

    private static bool HasDigits(string written)
    {
        foreach (var c in written)
            if (c is >= '1' and <= '9') return true;

        return false;
    }

    // ── Numbers ────────────────────────────────────────────────────────────

    /// <summary>A number as a numeric section writes it.</summary>
    private static string Numbered(double value, string section)
    {
        // The section as pieces: what is written as it is, and the digits' placeholders and what changes the number.
        var tokens = Tokens(section);

        var percent = tokens.Count(token => token is { Literal: false, Text: "%" });
        value *= Math.Pow(100, percent);

        var exponentAt = tokens.FindIndex(token => !token.Literal && token.Text.Length > 1 && char.ToUpperInvariant(token.Text[0]) == 'E');
        var slashAt = tokens.FindIndex(token => token is { Literal: false, Text: "/" });
        var pointAt = tokens.FindIndex(token => token is { Literal: false, Text: "." });

        // Thousands apart where a comma stands before a placeholder of the integer; a comma after the last placeholder of the integer or of
        // the fraction divides by a thousand.
        var firstDigit = tokens.FindIndex(IsPlaceholder);
        var integerEnd = pointAt >= 0 ? pointAt : exponentAt >= 0 ? exponentAt : tokens.Count;
        var grouped = false;
        var scale = 0;
        for (var at = firstDigit + 1; firstDigit >= 0 && at < tokens.Count; at++)
        {
            if (tokens[at] is not { Literal: false, Text: "," }) continue;

            var next = NextPlaceholder(tokens, at);
            var end = at < integerEnd ? integerEnd : exponentAt >= 0 ? exponentAt : tokens.Count;
            if (at < integerEnd && next >= 0 && next < integerEnd) grouped = true;
            else if (next < 0 || next >= end) scale++;
        }
        value /= Math.Pow(1000, scale);

        if (firstDigit < 0) return Literals(tokens, 0, tokens.Count);
        if (slashAt >= 0) return Fraction(value, tokens, slashAt);
        if (exponentAt >= 0) return Scientific(value, tokens, exponentAt, pointAt);

        return Plainly(value, tokens, pointAt, grouped);
    }

    private static bool IsPlaceholder((string Text, bool Literal) token) => !token.Literal && token.Text is "0" or "#" or "?";

    private static int NextPlaceholder(List<(string Text, bool Literal)> tokens, int after)
    {
        for (var at = after + 1; at < tokens.Count; at++)
            if (IsPlaceholder(tokens[at])) return at;

        return -1;
    }

    /// <summary>A section's pieces: each placeholder, point, comma, percent, slash and exponent alone, and every run of words written as they are.</summary>
    private static List<(string Text, bool Literal)> Tokens(string section)
    {
        var tokens = new List<(string, bool)>();
        for (var at = 0; at < section.Length; at++)
        {
            var c = section[at];
            switch (c)
            {
                case '"':
                {
                    var close = section.IndexOf('"', at + 1);
                    if (close < 0) close = section.Length;
                    tokens.Add((section[(at + 1)..close], true));
                    at = close;
                    break;
                }

                case '\\' when at + 1 < section.Length:
                    tokens.Add((section[++at].ToString(), true));
                    break;

                case '_' when at + 1 < section.Length:
                    // Room as wide as the character after it: a space.
                    tokens.Add((" ", true));
                    at++;
                    break;

                case '*' when at + 1 < section.Length:
                    // Fill the cell with the character after it: nothing, in a label.
                    at++;
                    break;

                case 'E' or 'e' when at + 1 < section.Length && section[at + 1] is '+' or '-':
                {
                    var end = at + 2;
                    while (end < section.Length && section[end] is '0' or '#' or '?') end++;
                    tokens.Add((section[at..end], false));
                    at = end - 1;
                    break;
                }

                case '0' or '#' or '?' or '.' or ',' or '%' or '/':
                    tokens.Add((c.ToString(), false));
                    break;

                case '@':
                    break;

                default:
                    tokens.Add((c.ToString(), true));
                    break;
            }
        }

        return tokens;
    }

    private static string Literals(List<(string Text, bool Literal)> tokens, int from, int to)
    {
        var text = new StringBuilder();
        for (var at = from; at < to; at++)
            if (tokens[at].Literal || tokens[at].Text is "%") text.Append(tokens[at].Text);

        return text.ToString();
    }

    /// <summary>A number with its integer and its fraction written into their placeholders.</summary>
    private static string Plainly(double value, List<(string Text, bool Literal)> tokens, int pointAt, bool grouped)
    {
        var integerTokens = pointAt >= 0 ? tokens.GetRange(0, pointAt) : tokens;
        var fractionTokens = pointAt >= 0 ? tokens.GetRange(pointAt + 1, tokens.Count - pointAt - 1) : [];

        var fractionPlaces = fractionTokens.Count(IsPlaceholder);
        var rounded = Math.Round(value, Math.Min(fractionPlaces, 15), MidpointRounding.AwayFromZero);
        var written = rounded.ToString("F" + fractionPlaces, CultureInfo.InvariantCulture);
        var point = written.IndexOf('.');
        var integerDigits = point < 0 ? written : written[..point];
        var fractionDigits = point < 0 ? string.Empty : written[(point + 1)..];
        if (integerDigits == "0") integerDigits = string.Empty;

        var text = new StringBuilder();
        text.Append(Integer(integerDigits, integerTokens, grouped));

        if (pointAt >= 0)
        {
            text.Append('.');
            text.Append(Fractional(fractionDigits, fractionTokens));
        }

        return text.ToString();
    }

    /// <summary>The integer's digits written into the placeholders before the point, right to left, the leftmost taking every digit left over.</summary>
    private static string Integer(string digits, List<(string Text, bool Literal)> tokens, bool grouped)
    {
        var placeholders = tokens.Count(IsPlaceholder);
        var zeros = tokens.Count(token => token is { Literal: false, Text: "0" });
        if (digits.Length < zeros) digits = new string('0', zeros - digits.Length) + digits;

        if (grouped)
        {
            var groupedDigits = new StringBuilder();
            for (var at = 0; at < digits.Length; at++)
            {
                if (at > 0 && (digits.Length - at) % 3 == 0) groupedDigits.Append(',');
                groupedDigits.Append(digits[at]);
            }

            // The digits as one, where the first placeholder stands; what is written round the placeholders kept round them.
            var first = tokens.FindIndex(IsPlaceholder);
            var last = tokens.FindLastIndex(IsPlaceholder);
            return Literals(tokens, 0, Math.Max(first, 0)) + groupedDigits + (first < 0 ? string.Empty : Literals(tokens, last + 1, tokens.Count));
        }

        var built = new StringBuilder();
        var left = digits.Length;
        var seen = 0;
        for (var at = tokens.Count - 1; at >= 0; at--)
        {
            var token = tokens[at];
            if (!IsPlaceholder(token))
            {
                if (token.Literal || token.Text == "%") built.Insert(0, token.Text);
                continue;
            }

            seen++;
            if (seen == placeholders)
            {
                // The leftmost placeholder takes every digit still left.
                built.Insert(0, left > 0 ? digits[..left] : token.Text == "?" ? " " : string.Empty);
                left = 0;
                continue;
            }

            if (left > 0) built.Insert(0, digits[--left]);
            else if (token.Text == "?") built.Insert(0, ' ');
        }

        // A format with no placeholder before its point still writes the integer, after what it writes before it.
        if (placeholders == 0 && digits.Length > 0) built.Append(digits);

        return built.ToString();
    }

    /// <summary>The fraction's digits written into the placeholders after the point, left to right, trailing noughts dropped where a <c>#</c> stands.</summary>
    private static string Fractional(string digits, List<(string Text, bool Literal)> tokens)
    {
        var built = new StringBuilder();
        var used = 0;
        var placeholders = tokens.Where(IsPlaceholder).Select(token => token.Text).ToList();

        // How many of the digits are written: every one up to the last that is not a nought, or a placeholder that writes one anyway.
        var keep = digits.Length;
        while (keep > 0 && digits[keep - 1] == '0' && placeholders[keep - 1] != "0") keep--;

        foreach (var token in tokens)
        {
            if (!IsPlaceholder(token))
            {
                if (token.Literal || token.Text == "%") built.Append(token.Text);
                continue;
            }

            if (used < keep) built.Append(digits[used]);
            else if (token.Text == "?") built.Append(' ');
            used++;
        }

        return built.ToString();
    }

    /// <summary>A number in scientific notation: its mantissa as the placeholders before the exponent write it, then the exponent.</summary>
    private static string Scientific(double value, List<(string Text, bool Literal)> tokens, int exponentAt, int pointAt)
    {
        var integerPlaces = Math.Max(1, tokens.Take(pointAt >= 0 ? pointAt : exponentAt).Count(IsPlaceholder));
        var exponent = value == 0 ? 0 : (int)Math.Floor(Math.Log10(Math.Abs(value)));

        // Engineering notation where several integer places are written: the exponent a multiple of them.
        if (integerPlaces > 1) exponent -= ((exponent % integerPlaces) + integerPlaces) % integerPlaces;

        var before = tokens.GetRange(0, exponentAt);
        var places = pointAt >= 0 && pointAt < exponentAt ? tokens.Skip(pointAt + 1).Take(exponentAt - pointAt - 1).Count(IsPlaceholder) : 0;
        var mantissa = Math.Round(value / Math.Pow(10, exponent), places, MidpointRounding.AwayFromZero);

        // A mantissa rounded up to the next power is written a power on.
        if (Math.Abs(mantissa) >= Math.Pow(10, integerPlaces))
        {
            exponent += integerPlaces;
            mantissa = Math.Round(value / Math.Pow(10, exponent), places, MidpointRounding.AwayFromZero);
        }

        var mark = tokens[exponentAt].Text;
        var exponentDigits = Math.Max(1, mark.Length - 2);
        var sign = exponent < 0 ? "-" : mark[1] == '+' ? "+" : string.Empty;

        return Plainly(mantissa, before, before.FindIndex(token => token is { Literal: false, Text: "." }), grouped: false)
               + mark[0] + sign + Math.Abs(exponent).ToString(new string('0', exponentDigits), CultureInfo.InvariantCulture)
               + Literals(tokens, exponentAt + 1, tokens.Count);
    }

    /// <summary>A number as a whole and a fraction (<c># ?/?</c>), the denominator as many digits as its placeholders allow, or as written.</summary>
    private static string Fraction(double value, List<(string Text, bool Literal)> tokens, int slashAt)
    {
        var denominatorTokens = tokens.Skip(slashAt + 1).TakeWhile(token => IsPlaceholder(token) || (!token.Literal && token.Text != ".")).ToList();
        var written = string.Concat(tokens.Skip(slashAt + 1).TakeWhile(token => token.Literal && char.IsDigit(token.Text[0])).Select(token => token.Text));
        var fixedDenominator = int.TryParse(written, NumberStyles.Integer, CultureInfo.InvariantCulture, out var given) ? given : 0;

        // Whether a whole number is written before the fraction: placeholders, then a gap, then the numerator's.
        var numeratorStart = slashAt - 1;
        while (numeratorStart > 0 && IsPlaceholder(tokens[numeratorStart - 1])) numeratorStart--;
        var whole = tokens.Take(numeratorStart).Any(IsPlaceholder);

        var integer = whole ? Math.Floor(value) : 0;
        var remainder = value - integer;

        int numerator, denominator;
        if (fixedDenominator > 0)
        {
            denominator = fixedDenominator;
            numerator = (int)Math.Round(remainder * denominator);
        }
        else (numerator, denominator) = Closest(remainder, (int)Math.Pow(10, Math.Max(1, denominatorTokens.Count(IsPlaceholder))) - 1);

        if (numerator == denominator && whole)
        {
            integer++;
            numerator = 0;
        }

        var text = new StringBuilder();
        if (whole) text.Append(integer.ToString("0", CultureInfo.InvariantCulture)).Append(' ');
        if (numerator != 0 || !whole) text.Append(numerator.ToString(CultureInfo.InvariantCulture)).Append('/').Append(denominator.ToString(CultureInfo.InvariantCulture));

        return text.ToString().TrimEnd();
    }

    /// <summary>The fraction nearest <paramref name="value"/> (nought to one) whose denominator is at most <paramref name="largest"/>.</summary>
    private static (int Numerator, int Denominator) Closest(double value, int largest)
    {
        var best = (0, 1);
        var error = double.MaxValue;
        for (var denominator = 1; denominator <= largest; denominator++)
        {
            var numerator = (int)Math.Round(value * denominator);
            var off = Math.Abs(value - ((double)numerator / denominator));
            if (off < error - 1e-12)
            {
                best = (numerator, denominator);
                error = off;
            }
        }

        return best;
    }

    // ── Dates ──────────────────────────────────────────────────────────────

    /// <summary>The moment a serial number names: days since the last day of 1899 (with 1900 counted a leap year, as spreadsheets count it), or since 1904.</summary>
    public static DateTime Moment(double serial, bool date1904)
    {
        if (date1904) serial += 1462;

        // Day 60 is a 29 February 1900 that never was; the days before it stand a day later than the date-time's own count.
        if (serial < 61) serial += 1;

        var days = Math.Clamp(serial, -657434, 2958465);
        return DateTime.FromOADate(days);
    }

    private static readonly string[] Months = CultureInfo.InvariantCulture.DateTimeFormat.MonthNames;
    private static readonly string[] Days = CultureInfo.InvariantCulture.DateTimeFormat.DayNames;

    /// <summary>A date or a time as a section writes it.</summary>
    private static string Dated(double serial, string section, bool date1904)
    {
        var moment = Moment(serial, date1904);
        var lower = section.ToLowerInvariant();
        var twelveHour = lower.Contains("am/pm") || lower.Contains("a/p");

        var text = new StringBuilder();
        var lastWasHour = false;

        for (var at = 0; at < section.Length; at++)
        {
            var c = section[at];
            var l = char.ToLowerInvariant(c);

            if (c == '"')
            {
                var close = section.IndexOf('"', at + 1);
                if (close < 0) close = section.Length;
                text.Append(section, at + 1, close - at - 1);
                at = close;
                continue;
            }

            if (c == '\\' && at + 1 < section.Length)
            {
                text.Append(section[++at]);
                continue;
            }

            if (lower.AsSpan(at).StartsWith("am/pm"))
            {
                text.Append(moment.Hour < 12 ? "AM" : "PM");
                at += 4;
                continue;
            }

            if (lower.AsSpan(at).StartsWith("a/p"))
            {
                text.Append(moment.Hour < 12 ? "A" : "P");
                at += 2;
                continue;
            }

            if (c == '[')
            {
                var close = section.IndexOf(']', at);
                if (close < 0) break;

                // Time elapsed: hours, minutes or seconds counted whole.
                var inside = section[(at + 1)..close].ToLowerInvariant();
                if (inside.Length == 0) { at = close; continue; }

                var span = TimeSpan.FromDays(Math.Clamp(serial, -1e7, 1e7));
                text.Append(inside[0] switch
                {
                    'h' => Math.Floor(span.TotalHours).ToString(CultureInfo.InvariantCulture),
                    'm' => Math.Floor(span.TotalMinutes).ToString(CultureInfo.InvariantCulture),
                    _ => Math.Floor(span.TotalSeconds).ToString(CultureInfo.InvariantCulture),
                });
                at = close;
                continue;
            }

            if (l is not ('y' or 'm' or 'd' or 'h' or 's'))
            {
                if (l == '0' && text.Length > 0)
                {
                    // Fractions of a second after a seconds' point.
                    var run = 0;
                    while (at + run < section.Length && section[at + run] == '0') run++;
                    var fraction = moment.TimeOfDay.TotalSeconds % 1;
                    text.Append(Math.Round(fraction * Math.Pow(10, run)).ToString(new string('0', run), CultureInfo.InvariantCulture));
                    at += run - 1;
                    continue;
                }

                text.Append(c);
                continue;
            }

            var length = 1;
            while (at + length < section.Length && char.ToLowerInvariant(section[at + length]) == l) length++;

            switch (l)
            {
                case 'y':
                    text.Append(length <= 2 ? (moment.Year % 100).ToString("00", CultureInfo.InvariantCulture) : moment.Year.ToString(CultureInfo.InvariantCulture));
                    break;

                case 'm' when lastWasHour || MinutesAhead(lower, at + length):
                    text.Append(length >= 2 ? moment.Minute.ToString("00", CultureInfo.InvariantCulture) : moment.Minute.ToString(CultureInfo.InvariantCulture));
                    break;

                case 'm':
                    text.Append(length switch
                    {
                        1 => moment.Month.ToString(CultureInfo.InvariantCulture),
                        2 => moment.Month.ToString("00", CultureInfo.InvariantCulture),
                        3 => Months[moment.Month - 1][..3],
                        5 => Months[moment.Month - 1][..1],
                        _ => Months[moment.Month - 1],
                    });
                    break;

                case 'd':
                    text.Append(length switch
                    {
                        1 => moment.Day.ToString(CultureInfo.InvariantCulture),
                        2 => moment.Day.ToString("00", CultureInfo.InvariantCulture),
                        3 => Days[(int)moment.DayOfWeek][..3],
                        _ => Days[(int)moment.DayOfWeek],
                    });
                    break;

                case 'h':
                {
                    var hour = twelveHour ? ((moment.Hour + 11) % 12) + 1 : moment.Hour;
                    text.Append(length >= 2 ? hour.ToString("00", CultureInfo.InvariantCulture) : hour.ToString(CultureInfo.InvariantCulture));
                    break;
                }

                case 's':
                    text.Append(length >= 2 ? moment.Second.ToString("00", CultureInfo.InvariantCulture) : moment.Second.ToString(CultureInfo.InvariantCulture));
                    break;
            }

            lastWasHour = l == 'h';
            if (l is 'd' or 'y') lastWasHour = false;
            at += length - 1;
        }

        return text.ToString();
    }

    /// <summary>Whether the next date part after <paramref name="at"/> is seconds — what makes an <c>m</c> before it minutes.</summary>
    private static bool MinutesAhead(string lower, int at)
    {
        for (; at < lower.Length; at++)
        {
            if (lower[at] == 's') return true;
            if (lower[at] is 'y' or 'd' or 'h' or 'm') return false;
        }

        return false;
    }
}
