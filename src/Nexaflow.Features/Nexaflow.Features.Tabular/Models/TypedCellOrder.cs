using System.Globalization;
using Nexaflow.Features.Tabular.Detection;

namespace Nexaflow.Features.Tabular.Models;

/// <summary>
/// How two cells of a column compare when the rows are ordered by it: as the numbers, dates or times the column is read as, where both cells
/// read as one, and as words otherwise — so "1,200" follows "900" in a number column, and a column evaluated as text sorts as text.
/// </summary>
public static class TypedCellOrder
{
    private static readonly char[] CurrencySigns = ['$', '€', '£', '¥', '₹', '¤'];

    public static int Compare(string? a, string? b, CsvDataType type)
    {
        a = (a ?? string.Empty).Trim();
        b = (b ?? string.Empty).Trim();
        switch (type)
        {
            case CsvDataType.Integer:
                // Thousands separators allowed, so "1,200" still sorts as a number; a decimal in a column read as integers falls
                // through to the decimal comparison rather than to words.
                if (long.TryParse(a, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var ai) &&
                    long.TryParse(b, NumberStyles.Integer | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var bi))
                    return ai.CompareTo(bi);
                goto case CsvDataType.Decimal;
            case CsvDataType.Decimal:
            case CsvDataType.Currency:
                if (decimal.TryParse(a.TrimStart(CurrencySigns).Trim(), NumberStyles.Number | NumberStyles.AllowExponent,
                                     CultureInfo.InvariantCulture, out var ad) &&
                    decimal.TryParse(b.TrimStart(CurrencySigns).Trim(), NumberStyles.Number | NumberStyles.AllowExponent,
                                     CultureInfo.InvariantCulture, out var bd))
                    return ad.CompareTo(bd);
                break;
            case CsvDataType.Date:
            case CsvDataType.DateTime:
            case CsvDataType.Time:
                if (DateTime.TryParse(a, CultureInfo.InvariantCulture, DateTimeStyles.None, out var adt) &&
                    DateTime.TryParse(b, CultureInfo.InvariantCulture, DateTimeStyles.None, out var bdt))
                    return adt.CompareTo(bdt);
                break;
        }
        return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
