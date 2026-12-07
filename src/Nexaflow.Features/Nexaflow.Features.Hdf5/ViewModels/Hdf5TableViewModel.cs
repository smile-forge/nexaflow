using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Hdf5.Models;
using Nexaflow.IO.Hdf5;

namespace Nexaflow.Features.Hdf5.ViewModels;

/// <summary>
/// A dataset as a table. Only runs of rows around those the grid wants are read — one hyperslab per run — so the table costs the same
/// over ten rows or ten billion. Reads the grid asks for go side by side rather than setting each other aside, so rows wanted far apart
/// at once are all read; a change of slice sets every read aside, keeps the place in the table where the rows stay the same, and reads
/// there afresh.
/// </summary>
public sealed partial class Hdf5TableViewModel : ObservableObject, IDisposable
{
    /// <summary>The rows read per run: a screenful and more.</summary>
    public const int WindowSize = 150;

    /// <summary>How wide a column of single values starts, and one of a record's fields or of 1-D data.</summary>
    private const double ElementColumnWidth = 110, ValueColumnWidth = 160;

    private readonly Hdf5TableReader _reader;

    // Every read under way through the slice as it stands, by the row it reads from; set aside together when the slice changes.
    private readonly Dictionary<int, Task> _reading = [];
    private CancellationTokenSource _slicing = new();

    public Hdf5TableViewModel(IHdf5Source source, Hdf5Object dataset, Hdf5SliceViewModel slice)
    {
        Dataset = dataset;
        Slice   = slice;
        _reader = new Hdf5TableReader(source, dataset);
        Rows    = new Hdf5TableRows(_reader, slice, ShowRow);
        slice.Changed += OnSliceChanged;
        Lay();
    }

    public Hdf5Object Dataset { get; }
    public Hdf5SliceViewModel Slice { get; }

    /// <summary>Every row of the table as the grid reads it: those of the runs read, the rest waiting.</summary>
    public Hdf5TableRows Rows { get; }

    /// <summary>The rows read from <see cref="FocalRow"/>: what the table shows there, and what the assistant is told it shows.</summary>
    public IReadOnlyList<Hdf5TableRow> Window => Rows.RunFrom(FocalRow);

    /// <summary>The column headings: the dataset's name for 1-D data, a record's fields, or the indices along the columns' dimension.</summary>
    [ObservableProperty] private IReadOnlyList<string> _columns = [];

    /// <summary>How wide each column starts.</summary>
    [ObservableProperty] private double _columnWidth = ValueColumnWidth;

    [ObservableProperty] private int _totalRowCount;
    [ObservableProperty] private int _focalRow;
    [ObservableProperty] private string? _problem;
    [ObservableProperty] private bool _isReading;

    /// <summary>Raised when something other than the grid moves to a row, so the grid scrolls to it.</summary>
    public event Action<int>? ScrollRequested;

    /// <summary>Reads the run from <see cref="FocalRow"/> — or waits for the read of it already under way.</summary>
    public Task RefreshWindowAsync() => ReadFrom(FocalRow);

    /// <summary>
    /// The grid wants the row at <paramref name="row"/>: where no run holds it and no read under way will, the run around it is read —
    /// centred, so it holds the screen the row stands on whichever way the grid scrolled to it — and is where the table now is.
    /// </summary>
    private void ShowRow(int row)
    {
        if (Rows.Holds(row, row) || _reading.Keys.Any(from => row >= from && row < from + WindowSize)) return;
        FocalRow = Math.Clamp(row - WindowSize / 2, 0, Math.Max(0, TotalRowCount - WindowSize));
        _ = ReadFrom(FocalRow);
    }

    /// <summary>Moves to a row, as the AI does to show the user one: the run from it is read, and the grid scrolls there.</summary>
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
        _slicing.Cancel();
        _slicing.Dispose();
    }

    /// <summary>
    /// Reads the run from <paramref name="from"/> through the slice as it stands, unless a read of it is under way already. The read is
    /// counted as under way before it starts, so its end — wherever that runs — always finds it there to let go of.
    /// </summary>
    private Task ReadFrom(int from)
    {
        if (_reading.TryGetValue(from, out var underway)) return underway;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _reading[from] = done.Task;
        IsReading = true;
        _ = ReadRunAsync(from, done, _slicing.Token);
        return done.Task;
    }

    private async Task ReadRunAsync(int from, TaskCompletionSource done, CancellationToken ct)
    {
        try
        {
            var rows = await _reader.ReadAsync(Slice.Snapshot(), from, WindowSize, ct);
            if (ct.IsCancellationRequested) return;
            Rows.Hold(from, rows);
            Problem = null;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is Hdf5Exception or ArgumentException or ObjectDisposedException)
        {
            if (!ct.IsCancellationRequested) Problem = ex.Message;
        }
        finally
        {
            // A read set aside by a change of slice is no longer counted: its place may hold the read that replaced it.
            if (_reading.TryGetValue(from, out var counted) && counted == done.Task) _reading.Remove(from);
            IsReading = _reading.Count > 0;
            done.TrySetResult();
        }
    }

    private void OnSliceChanged()
    {
        Lay();
        _ = RefreshWindowAsync();
    }

    /// <summary>
    /// Lays the slice on the table: its headings and the length of its rows. Every read through the slice that stood is set aside and
    /// every run read through it let go of. Rows of a new length are a table laid out afresh, read from its top; rows of the same length
    /// keep their place, waiting while they are read again.
    /// </summary>
    private void Lay()
    {
        _slicing.Cancel();
        _slicing.Dispose();
        _slicing = new CancellationTokenSource();
        _reading.Clear();
        IsReading = false;

        var view  = Slice.Snapshot();
        var names = view.ColumnNames(Dataset.Name);
        if (!names.SequenceEqual(Columns)) Columns = names;
        ColumnWidth = view.HasElementColumns ? ElementColumnWidth : ValueColumnWidth;

        var count = (int)Math.Min(view.RowExtent, int.MaxValue);
        if (count != TotalRowCount || Rows.Count != count)
        {
            TotalRowCount = count;
            FocalRow      = 0;
            Rows.Reset(count);
        }
        else Rows.ForgetRuns();
    }
}
