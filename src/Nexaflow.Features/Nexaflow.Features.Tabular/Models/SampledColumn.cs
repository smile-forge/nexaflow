using Nexaflow.Features.Tabular.Detection;

namespace Nexaflow.Features.Tabular.Models;

/// <summary>
/// What a column holds where the grid has read it: up to <see cref="Cap"/> of its non-blank cells, from the rows in view. Enough to say which
/// separators split its values, which types every value reads as, how many parts a split makes, and how far the column's type has to widen
/// to hold them — what the column's actions offer and how its header is typed.
/// </summary>
public sealed class SampledColumn
{
    /// <summary>The most cells a sample keeps.</summary>
    public const int Cap = 100;

    /// <summary>The characters a column can be split by, in the order its menu offers them.</summary>
    public static IReadOnlyList<char> SplitCandidates { get; } = ['\t', ',', ';', '|', ' ', '-', '/', ':', '_', '.'];

    private readonly List<string> _values = [];

    public IReadOnlyList<string> Values => _values;

    public void Clear() => _values.Clear();

    /// <summary>Takes <paramref name="cell"/> into the sample, unless it is blank or the sample is full.</summary>
    public void Add(string cell)
    {
        if (_values.Count >= Cap || string.IsNullOrWhiteSpace(cell)) return;
        _values.Add(cell);
    }

    /// <summary>Whether any sampled value holds <paramref name="separator"/> — whether splitting by it would split anything.</summary>
    public bool Contains(char separator)
    {
        foreach (var value in _values)
            if (value.Contains(separator)) return true;
        return false;
    }

    /// <summary>
    /// Whether every sampled value reads as <paramref name="target"/>. Any column reads as text; an empty sample reads as nothing else.
    /// </summary>
    public bool ReadsAs(CsvDataType target)
    {
        if (target == CsvDataType.String) return true;
        if (_values.Count == 0) return false;
        foreach (var value in _values)
            if (!Fits(ColumnTypeInferrer.ClassifyCell(value), target)) return false;
        return true;
    }

    /// <summary>
    /// How many cells a split by <paramref name="separator"/> makes: the most parts any sampled value splits into, and never fewer than two.
    /// </summary>
    public int SplitArity(char separator)
    {
        var arity = 2;
        foreach (var value in _values)
        {
            var parts = 1;
            foreach (var ch in value)
                if (ch == separator) parts++;
            if (parts > arity) arity = parts;
        }
        return arity;
    }

    /// <summary>
    /// <paramref name="current"/>, widened as far as the sample needs — an integer column that turned up a decimal reads as decimals — and
    /// never narrowed, so a column's type does not flip back and forth as the view moves through a file of locally uniform data.
    /// </summary>
    public CsvDataType Widen(CsvDataType current)
        => _values.Count == 0 ? current : ColumnTypeInferrer.Promote(current, ColumnTypeInferrer.AggregateColumn(_values));

    private static bool Fits(CsvDataType actual, CsvDataType target) =>
        actual == target ||
        (target == CsvDataType.Decimal  && actual is CsvDataType.Integer or CsvDataType.Currency) ||
        (target == CsvDataType.DateTime && actual is CsvDataType.Date or CsvDataType.Time) ||
        (target == CsvDataType.Currency && actual is CsvDataType.Integer or CsvDataType.Decimal);
}
