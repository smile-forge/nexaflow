using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Tabular.Models;

namespace Nexaflow.Features.Tabular.ViewModels;

/// <summary>
/// What the filter panel shows for one column's filter: the words, numbers, dates or truths the person types or ticks, put into the filter
/// as they change — each a change the page reads the rows again for. Each kind is drawn by its own template.
/// </summary>
public abstract class ColumnFilterEditor : ObservableObject
{
    protected ColumnFilterEditor(TabularColumnViewModel column) => Column = column;

    /// <summary>The column whose filter this sets.</summary>
    public TabularColumnViewModel Column { get; }

    /// <summary>The filter changed.</summary>
    protected void Applied() => Column.NotifyFilterChanged();

    /// <summary>The editor for <paramref name="column"/>'s filter, of its kind.</summary>
    public static ColumnFilterEditor For(TabularColumnViewModel column) => column.Filter switch
    {
        NumericColumnFilter numbers => new NumberFilterEditor(column, numbers),
        DateColumnFilter dates      => new DateFilterEditor(column, dates),
        BooleanColumnFilter truths  => new TruthFilterEditor(column, truths),
        StringColumnFilter words    => new TextFilterEditor(column, words),
        var other                   => throw new ArgumentOutOfRangeException(nameof(column), other.GetType().Name, "A filter with no editor."),
    };
}

/// <summary>Words a cell must contain.</summary>
public sealed class TextFilterEditor(TabularColumnViewModel column, StringColumnFilter filter) : ColumnFilterEditor(column)
{
    public string Text
    {
        get => filter.Text ?? string.Empty;
        set
        {
            if (value == Text) return;
            filter.Text = value;
            OnPropertyChanged();
            Applied();
        }
    }
}

/// <summary>The least and the most a cell's number may be: either, both or neither. Words that read as no number set no bound.</summary>
public sealed partial class NumberFilterEditor(TabularColumnViewModel column, NumericColumnFilter filter) : ColumnFilterEditor(column)
{
    [ObservableProperty] private string _minText = string.Empty;
    [ObservableProperty] private string _maxText = string.Empty;

    partial void OnMinTextChanged(string value) => Take(Parse(value), filter.Min, bound => filter.Min = bound);

    partial void OnMaxTextChanged(string value) => Take(Parse(value), filter.Max, bound => filter.Max = bound);

    private void Take(decimal? bound, decimal? was, Action<decimal?> set)
    {
        if (bound == was) return;
        set(bound);
        Applied();
    }

    private static decimal? Parse(string text)
        => decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;
}

/// <summary>
/// The first and last moment a cell's date may be: each a day, and optionally a time of day on it in HH:mm:ss — what matters for a column
/// of date-times. A day alone is its start.
/// </summary>
public sealed partial class DateFilterEditor(TabularColumnViewModel column, DateColumnFilter filter) : ColumnFilterEditor(column)
{
    [ObservableProperty] private DateTime? _fromDate;
    [ObservableProperty] private string _fromTime = string.Empty;
    [ObservableProperty] private DateTime? _toDate;
    [ObservableProperty] private string _toTime = string.Empty;

    partial void OnFromDateChanged(DateTime? value) => TakeFrom();
    partial void OnFromTimeChanged(string value) => TakeFrom();
    partial void OnToDateChanged(DateTime? value) => TakeTo();
    partial void OnToTimeChanged(string value) => TakeTo();

    private void TakeFrom()
    {
        var from = Moment(FromDate, FromTime);
        if (from == filter.From) return;
        filter.From = from;
        Applied();
    }

    private void TakeTo()
    {
        var to = Moment(ToDate, ToTime);
        if (to == filter.To) return;
        filter.To = to;
        Applied();
    }

    private static DateTime? Moment(DateTime? day, string time)
    {
        if (day is not { } date) return null;
        return TimeSpan.TryParse(time, CultureInfo.InvariantCulture, out var ofDay) ? date.Date + ofDay : date.Date;
    }
}

/// <summary>Whether a cell reading true, and one reading false, are shown.</summary>
public sealed class TruthFilterEditor(TabularColumnViewModel column, BooleanColumnFilter filter) : ColumnFilterEditor(column)
{
    public bool ShowTrue
    {
        get => filter.ShowTrue;
        set
        {
            if (value == filter.ShowTrue) return;
            filter.ShowTrue = value;
            OnPropertyChanged();
            Applied();
        }
    }

    public bool ShowFalse
    {
        get => filter.ShowFalse;
        set
        {
            if (value == filter.ShowFalse) return;
            filter.ShowFalse = value;
            OnPropertyChanged();
            Applied();
        }
    }
}
