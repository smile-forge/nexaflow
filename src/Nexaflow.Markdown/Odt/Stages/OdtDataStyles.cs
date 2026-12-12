using System.Globalization;
using System.Text;
using System.Xml;

using static Nexaflow.Markdown.Odt.Stages.OdtNames;

namespace Nexaflow.Markdown.Odt.Stages;

/// <summary>
/// A value as a cell or a form's control holds it apart from its words: a number, a date, a time, a truth or a string — what its data style
/// shows it as.
/// </summary>
internal readonly record struct OdtValue(double? Number = null, DateTime? Date = null, TimeSpan? Time = null, bool? Truth = null, string? Said = null)
{
    /// <summary>
    /// The value an element holds in <c>office:value-type</c> and the attribute that type writes its value in — or null where it holds none
    /// or its type is a string's.
    /// </summary>
    public static OdtValue? Of(OdtElementNode element)
    {
        var invariant = CultureInfo.InvariantCulture;

        return element[Office.ValueType] switch
        {
            "float" or "percentage" or "currency" when double.TryParse(element[Office.Value], NumberStyles.Float, invariant, out var number) => new OdtValue(Number: number),
            "date" when element[Office.DateValue] is { } date && DateTime.TryParse(date, invariant, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var when) => new OdtValue(Date: when),
            "time" when element[Office.TimeValue] is { } time && Duration(time) is { } span => new OdtValue(Time: span),
            "boolean" when element[Office.BooleanValue] is { } truth => new OdtValue(Truth: truth == "true"),
            _ => null,
        };
    }

    /// <summary>An ISO duration, <c>PT12H12M00S</c>, as a time of day.</summary>
    private static TimeSpan? Duration(string written)
    {
        try
        {
            return XmlConvert.ToTimeSpan(written);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>
/// A value written as its data style says — <c>number:number-style</c>, <c>number:currency-style</c>, <c>number:percentage-style</c>,
/// <c>number:date-style</c>, <c>number:time-style</c>, <c>number:boolean-style</c> — part by part: its digits, decimals and grouping; its
/// day, month and year, short or long; its hours, minutes and seconds and the half of the day; and the words written between. With no
/// style, as an office suite writes it plainly.
/// </summary>
internal static class OdtDataStyles
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary><paramref name="value"/> as <paramref name="style"/> writes it, or as written plainly where there is no style.</summary>
    public static string Written(OdtValue value, OdtElementNode? style)
    {
        if (style is null) return Plainly(value);

        var said = new StringBuilder();
        foreach (var part in style.Elements)
        {
            if (part.Name.Space != NumberSpace)
            {
                continue;
            }

            switch (part.Name.Local)
            {
                case "text":
                    said.Append(OdtWords.Characters(part));
                    break;

                // A percentage's number is written a hundred times what it holds.
                case "number":
                    said.Append(Digits((value.Number ?? 0) * (style.Name.Local == "percentage-style" ? 100 : 1), part));
                    break;

                case "currency-symbol":
                    said.Append(OdtWords.Characters(part) is { Length: > 0 } symbol ? symbol : "$");
                    break;

                case "day" when value.Date is { } day:
                    said.Append(day.Day.ToString(Long(part) ? "00" : "0", Invariant));
                    break;

                case "month" when value.Date is { } month:
                    said.Append(part[Number.Textual] == "true"
                        ? Invariant.DateTimeFormat.GetMonthName(month.Month) is var name && Long(part) ? name : Invariant.DateTimeFormat.GetAbbreviatedMonthName(month.Month)
                        : month.Month.ToString(Long(part) ? "00" : "0", Invariant));
                    break;

                case "year" when value.Date is { } year:
                    said.Append(Long(part) ? year.Year.ToString("0000", Invariant) : (year.Year % 100).ToString("00", Invariant));
                    break;

                case "day-of-week" when value.Date is { } week:
                    said.Append(Long(part) ? Invariant.DateTimeFormat.GetDayName(week.DayOfWeek) : Invariant.DateTimeFormat.GetAbbreviatedDayName(week.DayOfWeek));
                    break;

                case "hours":
                {
                    var hours = Of(value).Hours;
                    if (style.Elements.Any(each => each.Name.Space == NumberSpace && each.Name.Local == "am-pm")) hours = hours % 12 == 0 ? 12 : hours % 12;
                    said.Append(hours.ToString(Long(part) ? "00" : "0", Invariant));
                    break;
                }

                case "minutes":
                    said.Append(Of(value).Minutes.ToString(Long(part) ? "00" : "0", Invariant));
                    break;

                case "seconds":
                    said.Append(Of(value).Seconds.ToString(Long(part) ? "00" : "0", Invariant));
                    break;

                case "am-pm":
                    said.Append(Of(value).Hours < 12 ? "AM" : "PM");
                    break;

                case "boolean":
                    said.Append(value.Truth == true ? "TRUE" : "FALSE");
                    break;

                case "text-content":
                    said.Append(value.Said);
                    break;
            }
        }

        return said.ToString();
    }

    /// <summary>A value with no style to write it by: a number in its shortest form, a date as day, month and year, a time to the second.</summary>
    private static string Plainly(OdtValue value) =>
        value.Number is { } number ? number.ToString("0.##########", Invariant)
        : value.Date is { } date ? date.ToString("dd/MM/yyyy", Invariant)
        : value.Time is { } time ? $"{time.Hours:00}:{time.Minutes:00}:{time.Seconds:00}"
        : value.Truth is { } truth ? (truth ? "TRUE" : "FALSE")
        : value.Said ?? string.Empty;

    /// <summary>A number as a <c>number:number</c> writes it: so many decimals, so many digits at least before the point, grouped by thousands where it says.</summary>
    private static string Digits(double number, OdtElementNode part)
    {
        var decimals = int.TryParse(part[Number.DecimalPlaces], NumberStyles.Integer, Invariant, out var places) ? Math.Clamp(places, 0, 15) : 0;
        var least = int.TryParse(part[Number.MinIntegerDigits], NumberStyles.Integer, Invariant, out var digits) ? Math.Clamp(digits, 0, 30) : 1;
        var grouped = part[Number.Grouping] == "true";

        var format = (grouped ? "#," : string.Empty) + new string('0', Math.Max(least, 1)) + (decimals > 0 ? "." + new string('0', decimals) : string.Empty);
        return Math.Abs(number).ToString(format, Invariant) is var written && number < 0 ? "-" + written : written;
    }

    /// <summary>Whether a part is written long — two digits, four for a year, a name whole.</summary>
    private static bool Long(OdtElementNode part) => part[Number.Style] == "long";

    /// <summary>The time of day a value holds: its time, or its date's.</summary>
    private static TimeSpan Of(OdtValue value) => value.Time ?? value.Date?.TimeOfDay ?? TimeSpan.Zero;
}
