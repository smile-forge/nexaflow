using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Hdf5.Models;
using Nexaflow.IO.Hdf5;

namespace Nexaflow.Features.Hdf5.ViewModels;

/// <summary>
/// A dataset as a table. Only the window of rows around those on screen is read — one hyperslab per window — so the table costs the
/// same over ten rows or ten billion; a newer window supersedes one still being read. A change of slice keeps the place in the table
/// where the rows stay the same and reads the window there afresh.
/// </summary>
public sealed partial class Hdf5TableViewModel : ObservableObject, IDisposable
{
    /// <summary>The rows read per window: a screenful and more.</summary>
    public const int WindowSize = 150;

    /// <summary>Rows read above the first on screen, so scrolling back a little reads nothing.</summary>
    private const int Lead = WindowSize / 4;

    /// <summary>How wide a column of single values starts, and one of a record's fields or of 1-D data.</summary>
    private const double ElementColumnWidth = 110, ValueColumnWidth = 160;

    private readonly Hdf5TableReader _reader;
    private CancellationTokenSource _windowCts = new();

    // The window being read, so the grid asking for rows it is about to have does not start it again.
    private (int From, int Count)? _reading;

    public Hdf5TableViewModel(IHdf5Source source, Hdf5Object dataset, Hdf5SliceViewModel slice)
    {
        Dataset = dataset;
        Slice   = slice;
        _reader = new Hdf5TableReader(source, dataset);
        slice.Changed += OnSliceChanged;
        Lay();
    }

    public Hdf5Object Dataset { get; }
    public Hdf5SliceViewModel Slice { get; }

    /// <summary>Every row of the table as the grid reads it: those of the window read, the rest waiting.</summary>
    public Hdf5TableRows Rows { get; } = new();

    /// <summary>The rows read: the window starting at <see cref="FocalRow"/>.</summary>
    public IReadOnlyList<Hdf5TableRow> Window => Rows.Window;

    /// <summary>The column headings: the dataset's name for 1-D data, a record's fields, or the indices along the columns' dimension.</summary>
    [ObservableProperty] private IReadOnlyList<string> _columns = [];

    /// <summary>How wide each column starts.</summary>
    [ObservableProperty] private double _columnWidth = ValueColumnWidth;

    [ObservableProperty] private int _totalRowCount;
    [ObservableProperty] private int _focalRow;
    [ObservableProperty] private string? _problem;
    [ObservableProperty] private bool _isReading;

    /// <summary>Raised when something other than the grid moves the window, so the grid scrolls to it.</summary>
    public event Action<int>? ScrollRequested;

    /// <summary>Reads the window starting at <see cref="FocalRow"/>, dropping any read it supersedes.</summary>
    public async Task RefreshWindowAsync()
    {
        _windowCts.Cancel();
        _windowCts.Dispose();
        _windowCts = new CancellationTokenSource();
        var ct   = _windowCts.Token;
        var from = FocalRow;

        _reading  = (from, WindowSize);
        IsReading = true;
        try
        {
            var rows = await _reader.ReadAsync(Slice.Snapshot(), from, WindowSize, ct);
            if (ct.IsCancellationRequested) return;
            Rows.Show(from, rows);
            Problem = null;
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is Hdf5Exception or ArgumentException or ObjectDisposedException)
        {
            if (ct.IsCancellationRequested) return;
            Rows.Show(from, []);
            Problem = ex.Message;
        }
        _reading  = null;
        IsReading = false;
    }

    /// <summary>
    /// The grid shows rows <paramref name="first"/> to <paramref name="last"/>: where neither the window read nor the one being read
    /// holds them all, the window is read afresh from a little above the first.
    /// </summary>
    public void ShowRows(int first, int last)
    {
        if (first < 0 || last < first || Rows.Holds(first, last) || Reading(first, last)) return;
        FocalRow = Math.Max(0, Math.Min(first - Lead, last + 1 - WindowSize + Lead));
        _ = RefreshWindowAsync();
    }

    private bool Reading(int first, int last) =>
        _reading is { } r && first >= r.From && Math.Min(last, TotalRowCount - 1) < r.From + r.Count;

    /// <summary>Moves the window to a row, as the AI does to show the user one.</summary>
    public Task ScrollToAsync(int row)
    {
        FocalRow = Math.Clamp(row, 0, Math.Max(0, TotalRowCount - 1));
        var reading = RefreshWindowAsync();
        ScrollRequested?.Invoke(FocalRow);
        return reading;
    }

    public void Dispose()
    {
        Slice.Changed -= OnSliceChanged;
        _windowCts.Cancel();
        _windowCts.Dispose();
    }

    private void OnSliceChanged()
    {
        Lay();
        _ = RefreshWindowAsync();
    }

    /// <summary>
    /// Lays the slice on the table: its headings and the length of its rows. Rows of a new length are a table laid out afresh, read from
    /// its top; rows of the same length keep their place while the window there is read again — waiting, where the columns changed.
    /// </summary>
    private void Lay()
    {
        var view  = Slice.Snapshot();
        var names = view.ColumnNames(Dataset.Name);
        var newColumns = !names.SequenceEqual(Columns);
        if (newColumns) Columns = names;
        ColumnWidth = view.HasElementColumns ? ElementColumnWidth : ValueColumnWidth;

        var count = (int)Math.Min(view.RowExtent, int.MaxValue);
        if (count != TotalRowCount || Rows.Count != count)
        {
            TotalRowCount = count;
            FocalRow      = 0;
            Rows.Reset(count);
        }
        // Cells read for other columns would stand under the new headings until the window is read again: they wait instead.
        else if (newColumns) Rows.Show(Rows.WindowStart, []);
    }
}
