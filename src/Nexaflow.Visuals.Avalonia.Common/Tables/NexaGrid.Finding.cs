using System.Diagnostics;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using ComposedPayload = Nexaflow.Interaction.ComposedPayload;
using Nexaflow.Interaction.Grid;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

public partial class NexaGrid
{
    public static readonly StyledProperty<bool> CanCopyRowsProperty =
        AvaloniaProperty.Register<NexaGrid, bool>(nameof(CanCopyRows));

    public static readonly StyledProperty<long> CopyByteLimitProperty =
        AvaloniaProperty.Register<NexaGrid, long>(nameof(CopyByteLimit), 32L * 1024 * 1024);



    /// <summary>
    /// Whether the copy keys put the selection on the clipboard as tab-separated text — a row a line, a column a field — which a
    /// spreadsheet pastes into cells. Off where the copy keys mean something else on the page, as a file list's copy the files.
    /// </summary>
    public bool CanCopyRows
    {
        get => GetValue(CanCopyRowsProperty);
        set => SetValue(CanCopyRowsProperty, value);
    }

    /// <summary>
    /// How much text, in bytes, a copy gathers before it asks, in its strip beneath the rows, whether to go on: 32 MB, more than
    /// any selection a spreadsheet takes in one paste, so only a copy of a whole long table is asked about.
    /// </summary>
    public long CopyByteLimit
    {
        get => GetValue(CopyByteLimitProperty);
        set => SetValue(CopyByteLimitProperty, value);
    }



    // ── Working down the rows without holding the window ───────────────────

    /// <summary>How long a search or a copy works before it lets the window take its input and draw: well inside a frame.</summary>
    private static readonly TimeSpan WorkSlice = TimeSpan.FromMilliseconds(8);

    /// <summary>Lets the input and the drawing waiting on the UI thread go first, then carries on.</summary>
    private static async Task YieldToWindow() => await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);

    /// <summary>A search or a copy under way goes by index: the rows changed under it, so it stops.</summary>
    private void StopRowWork()
    {
        _finding?.Cancel();
        _copying?.Cancel();
    }

    // ── Typing to find a row ───────────────────────────────────────────────

    /// <summary>How long typing may pause and still be one word looked for: the reader's typing rhythm, not a deadline.</summary>
    private static readonly TimeSpan TypingPause = TimeSpan.FromSeconds(1);

    private readonly StringBuilder _typed = new();
    private DateTime _typedAt;
    private CancellationTokenSource? _finding;

    /// <summary>
    /// Letters typed into a grid of rows go to the first row after the keyboard's whose name begins with them, as Explorer's
    /// list does: typed quickly they spell one word; the same letter again steps on to the next row it begins. The grid
    /// searches a list it holds itself, a slice at a time, so a long list never holds the window; a list holding a window of
    /// its rows searches itself (<see cref="IFindableRows"/>, by the naming column's sort key), and one that cannot is not
    /// searched. Each letter sets the search before it aside. Returns whether the grid looks for what was typed.
    /// </summary>
    public bool FindByTyping(string text)
    {
        if (string.IsNullOrEmpty(text) || _rows.Count == 0 || NamingColumn is not { } naming) return false;
        var findable = naming.SortKey is not null ? _rows as IFindableRows : null;
        if (findable is null && _rows is IWindowedRows) return false;

        var now = DateTime.UtcNow;
        if (now - _typedAt > TypingPause) _typed.Clear();
        _typedAt = now;
        _typed.Append(text);

        var word = _typed.ToString();
        // One letter pressed again and again steps through the rows it begins, rather than spelling "ss".
        var stepping = word.Length > 1 && word.All(c => char.ToUpperInvariant(c) == char.ToUpperInvariant(word[0]));
        var sought = stepping ? word[..1] : word;
        // A letter steps on past a row it already chose; a row the keyboard is merely on — the first, as the focus comes in — is
        // looked at first.
        var current = _selection.Current.Row;
        var past = sought.Length == 1 && current >= 0 && _selection.IsRowSelected(current) ? 1L : 0L;
        var from = (int)((Math.Max(0, current) + past) % _rows.Count);

        _finding?.Cancel();
        _finding = new CancellationTokenSource();
        var ct = _finding.Token;
        GoToFound(findable is not null ? findable.FindRowAsync(naming.SortKey!, sought, from, ct) : FindNamed(naming, sought, from, ct), ct);
        return true;
    }

    /// <summary>Selects the row a search found, and brings it into view — unless a later letter, or a change to the rows, set it aside.</summary>
    private async void GoToFound(Task<int> finding, CancellationToken ct)
    {
        int found;
        try
        {
            found = await finding;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        if (ct.IsCancellationRequested || found < 0 || found >= _rows.Count) return;
        _selection.Select(new GridCell(found, Math.Max(0, _selection.Current.Column)));
        ScrollIntoView(found);
    }

    /// <summary>The grid's own search of a list it holds: from <paramref name="from"/> round to it again, a slice at a time.</summary>
    private async Task<int> FindNamed(NexaGridColumn naming, string sought, int from, CancellationToken ct)
    {
        var rows = _rows;
        var count = rows.Count;
        var slice = Stopwatch.StartNew();
        for (var step = 0; step < count; step++)
        {
            var index = (int)((from + (long)step) % count);
            if (rows[index] is not IGridSection && naming.TextOf(rows[index]) is { } name
                && name.StartsWith(sought, StringComparison.CurrentCultureIgnoreCase)) return index;
            if (slice.Elapsed < WorkSlice) continue;

            await YieldToWindow();
            if (ct.IsCancellationRequested) return -1;
            slice.Restart();
        }
        return -1;
    }

    // ── Copying ────────────────────────────────────────────────────────────

    /// <summary>How many rows a copy reads at a time from a list holding a window of its rows.</summary>
    private const int CopyRunLength = 512;

    /// <summary>The most text a copy can hold, in characters: what one string can be, with room to spare.</summary>
    private const int CopyCharacterCeiling = 1 << 30;

    /// <summary>How long a copy runs before it shows how far it has got, so a quick one never flashes a strip.</summary>
    private static readonly TimeSpan CopyQuietTime = TimeSpan.FromMilliseconds(300);

    /// <summary>How long the strip says a copy was too large before it goes.</summary>
    private static readonly TimeSpan CopyRefusalTime = TimeSpan.FromSeconds(4);

    private CancellationTokenSource? _copying;
    private Control? _copyStrip;
    private TextBlock? _copyWords;
    private Button? _copyStop;
    private IDisposable? _copyStripTimer;

    /// <summary>What a copy goes down: the selected rows in runs, the columns, and whether each cell of them is picked.</summary>
    private sealed record CopyPlan(IReadOnlyList<IndexRange> Runs, IReadOnlyList<NexaGridColumn> Columns, Func<int, int, bool> Picked)
    {
        public long RowCount { get; } = Runs.Sum(run => (long)run.Count);
    }

    /// <summary>How a copy ended.</summary>
    private enum CopyEnd
    {
        Gathered,
        Stopped,
        TooLarge,
    }

    /// <summary>The selection as a copy goes down it — taken as it stands when the copy is asked for; null when nothing is selected.</summary>
    private CopyPlan? PlanCopy()
    {
        switch (_selection.Unit)
        {
            case GridSelectionUnit.Row when !_selection.Rows.IsEmpty:
                return new CopyPlan([.. _selection.Rows.Runs], [.. _columns], static (_, _) => true);
            case GridSelectionUnit.Column when !_selection.Columns.IsEmpty && _rows.Count > 0:
                return new CopyPlan([new IndexRange(0, _rows.Count - 1)], [.. _selection.Columns.Indexes().Select(i => _columns[i])],
                    static (_, _) => true);
            case GridSelectionUnit.Cell when _selection.Cells.Count > 0:
                var blocks = _selection.Cells.ToArray();
                var spanned = new IndexRanges();
                var across = new IndexRanges();
                foreach (var block in blocks)
                {
                    spanned.Add(block.Rows.First, block.Rows.Last);
                    across.Add(block.Columns.First, block.Columns.Last);
                }
                return new CopyPlan([.. spanned.Runs], [.. across.Indexes().Select(i => _columns[i])],
                    (row, column) => blocks.Any(b => b.Rows.Contains(row) && b.Columns.Contains(column)));
            default:
                return null;
        }
    }

    /// <summary>
    /// What is selected as tab-separated text, in the order the grid shows it: the selected rows' every column; the selected
    /// columns of every row; or, where cells are selected, the rows and columns they span, a cell not picked left empty. Each
    /// value is its column's words for it; tabs and line breaks inside a value are spaced out, so a value stays one field.
    /// <para>
    /// Gathered a slice at a time, so a long selection never holds the window. Rows a list holding a window of its rows has not
    /// read are read through it (<see cref="IWindowedRows.ReadRowsAsync"/>), never copied blank. Past
    /// <see cref="CopyByteLimit"/> it asks in its strip whether to go on, and stops unless told to. Null
    /// when nothing is selected or the copy stopped — asked to, told to, or past what one piece of text can hold.
    /// </para>
    /// </summary>
    public async Task<string?> SelectionAsTextAsync(CancellationToken ct = default) => (await GatherSelectionAsync(null, ct)).Text;

    private async Task<(string? Text, CopyEnd End)> GatherSelectionAsync(IProgress<(long Read, long Of)>? progress, CancellationToken ct)
    {
        if (PlanCopy() is not { } plan) return (null, CopyEnd.Stopped);
        var rows = _rows;
        var windowed = rows as IWindowedRows;
        var text = new StringBuilder();
        var asked = false;
        long read = 0;
        var slice = Stopwatch.StartNew();
        progress?.Report((0, plan.RowCount));

        foreach (var run in plan.Runs)
            for (long first = run.First; first <= run.Last; first += CopyRunLength)
            {
                var count = (int)Math.Min(CopyRunLength, run.Last - first + 1);
                var items = windowed is not null ? await windowed.ReadRowsAsync((int)first, count, ct) : null;
                ct.ThrowIfCancellationRequested();

                for (var i = 0; i < count; i++)
                {
                    if (read + i > 0) text.Append(Environment.NewLine);
                    var row = (int)first + i;
                    AppendRow(text, plan, row, items is not null ? items[i] : rows[row]);
                }
                read += count;
                progress?.Report((read, plan.RowCount));

                if (text.Length > CopyCharacterCeiling) return (null, CopyEnd.TooLarge);
                var bytes = text.Length * (long)sizeof(char);
                if (!asked && bytes > CopyByteLimit)
                {
                    asked = true;
                    if (!await AskToCopyOn(bytes, read, plan.RowCount, ct)) return (null, CopyEnd.Stopped);
                }

                if (slice.Elapsed < WorkSlice) continue;
                await YieldToWindow();
                ct.ThrowIfCancellationRequested();
                slice.Restart();
            }
        return (text.ToString(), CopyEnd.Gathered);
    }

    private static void AppendRow(StringBuilder text, CopyPlan plan, int row, object? item)
    {
        for (var c = 0; c < plan.Columns.Count; c++)
        {
            if (c > 0) text.Append('\t');
            if (plan.Picked(row, plan.Columns[c].DisplayIndex)) AppendField(text, plan.Columns[c].TextOf(item));
        }
    }

    /// <summary>A value as one field: its tabs and line breaks spaced out, a CR LF one space.</summary>
    private static void AppendField(StringBuilder text, string? value)
    {
        if (value is null) return;
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c == '\r' && i + 1 < value.Length && value[i + 1] == '\n') continue;
            text.Append(c is '\t' or '\r' or '\n' ? ' ' : c);
        }
    }

    /// <summary>
    /// Asks, in the copy's strip, whether to go on past <see cref="CopyByteLimit"/> — Copy all (or Enter) goes on, Stop (or Esc)
    /// stops — and waits for the answer. The question is the copy's own, beside the rows it is copying, so no window has to know of
    /// it. With no strip to ask in, the copy stops: one cut short at the limit would pass for the whole.
    /// </summary>
    private async Task<bool> AskToCopyOn(long bytes, long read, long of, CancellationToken ct)
    {
        if (_copyStrip is null || _copyWords is null || _copyGoOn is null) return false;
        var answer = _copyAnswer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _copyWords.Text = Str.Format("Common.Grid.CopyLimitFormat", SizeFormatter.FormatBytes(bytes), read, of);
        _copyGoOn.IsVisible = true;
        if (_copyStop is not null) _copyStop.IsVisible = true;
        _copyStrip.IsVisible = true;
        try
        {
            return await answer.Task.WaitAsync(ct);
        }
        finally
        {
            _copyAnswer = null;
            _copyGoOn.IsVisible = false;
            if (_showingCopyProgress) SayCopyReached();
            else _copyStrip.IsVisible = false;   // asked before the copy showed its progress: it shows that when its time comes
        }
    }

    /// <summary>
    /// Copies the selection to the clipboard as <see cref="SelectionAsTextAsync"/> gathers it. A copy that runs past a moment
    /// shows how far it has got, in a strip beneath the rows with a button — and Esc — to stop it; a copy already going is set
    /// aside for this one. Returns whether the text reached the clipboard.
    /// </summary>
    public async Task<bool> CopySelectionAsync()
    {
        _copying?.Cancel();
        using var copying = _copying = new CancellationTokenSource();
        var progress = new CopyProgress(this);
        ShowCopyStripAfter(CopyQuietTime, progress);
        try
        {
            var (text, end) = await GatherSelectionAsync(progress, copying.Token);
            if (end == CopyEnd.TooLarge)
            {
                ShowCopyRefusal();
                return false;
            }
            return text is not null && await ClipboardRouter.Write(this, ComposedPayload.OfText(text));
        }
        catch (OperationCanceledException) when (copying.IsCancellationRequested)
        {
            return false;
        }
        finally
        {
            if (_copying == copying)
            {
                _copying = null;
                if (!_refusingCopy) HideCopyStrip();
            }
        }
    }

    /// <summary>Stops the copy under way, as its strip's button and Esc do.</summary>
    public void StopCopy() => _copying?.Cancel();

    /// <summary>The copy keys, where the grid copies, start a copy — from the keyboard, so what goes wrong goes to the app's handler.</summary>
    private bool TryCopy(KeyEventArgs e)
    {
        if (!CanCopyRows || !IsCopyKey(e) || PlanCopy() is null) return false;
        CopyFromKeyboard();
        return true;
    }

    private async void CopyFromKeyboard() => await CopySelectionAsync();

    /// <summary>While a copy runs, Esc stops it; while it asks whether to go on, Enter goes on.</summary>
    private bool TryCopyStripKey(KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return false;
        if (e.Key == Key.Enter && _copyAnswer is { } answer)
        {
            answer.TrySetResult(true);
            return true;
        }
        if (e.Key != Key.Escape || _copying is null && _copyAnswer is null) return false;
        _copyAnswer?.TrySetResult(false);
        StopCopy();
        return true;
    }

    /// <summary>The platform's copy keys; Ctrl+C where it names none.</summary>
    private static bool IsCopyKey(KeyEventArgs e)
        => Application.Current?.PlatformSettings?.HotkeyConfiguration.Copy is { Count: > 0 } copy
            ? copy.Any(gesture => gesture.Matches(e))
            : e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control;

    // ── The copy's strip ───────────────────────────────────────────────────

    private bool _refusingCopy;
    private bool _showingCopyProgress;
    private (long Read, long Of) _copyReached;
    private Button? _copyGoOn;
    private TaskCompletionSource<bool>? _copyAnswer;

    /// <summary>How far a copy has got, said to the strip once it shows.</summary>
    private sealed class CopyProgress(NexaGrid grid) : IProgress<(long Read, long Of)>
    {
        public void Report((long Read, long Of) value)
        {
            grid._copyReached = value;
            if (grid._showingCopyProgress && grid._copyAnswer is null && !grid._refusingCopy) grid.SayCopyReached();
        }
    }

    internal void TakeCopyStrip(INameScope parts)
    {
        if (_copyStop is not null) _copyStop.Click -= OnCopyStopClicked;
        if (_copyGoOn is not null) _copyGoOn.Click -= OnCopyGoOnClicked;
        _copyStrip = parts.Find<Control>("PART_CopyStrip");
        _copyWords = parts.Find<TextBlock>("PART_CopyWords");
        _copyStop = parts.Find<Button>("PART_CopyStop");
        _copyGoOn = parts.Find<Button>("PART_CopyGoOn");
        if (_copyStop is not null)
        {
            _copyStop.Content = Str.Get("Common.Grid.CopyStop");
            _copyStop.Click += OnCopyStopClicked;
        }
        if (_copyGoOn is not null)
        {
            _copyGoOn.Content = Str.Get("Common.Grid.CopyAll");
            _copyGoOn.Click += OnCopyGoOnClicked;
        }
    }

    /// <summary>The strip beneath the rows that says how far a copy has got; null where the template has none.</summary>
    internal Control? CopyStrip => _copyStrip;

    private void OnCopyStopClicked(object? sender, RoutedEventArgs e)
    {
        _copyAnswer?.TrySetResult(false);
        StopCopy();
    }

    private void OnCopyGoOnClicked(object? sender, RoutedEventArgs e) => _copyAnswer?.TrySetResult(true);

    private void ShowCopyStripAfter(TimeSpan quiet, CopyProgress progress)
    {
        _copyStripTimer?.Dispose();
        _refusingCopy = false;
        _showingCopyProgress = false;
        _copyReached = default;
        _copyStripTimer = DispatcherTimer.RunOnce(() =>
        {
            if (_copying is null || _copyStrip is null) return;
            _showingCopyProgress = true;
            _copyStrip.IsVisible = true;
            if (_copyStop is not null) _copyStop.IsVisible = true;
            if (_copyAnswer is null) SayCopyReached();
        }, quiet);
    }

    private void SayCopyReached()
    {
        if (_copyWords is not null) _copyWords.Text = Str.Format("Common.Grid.CopyingFormat", _copyReached.Read, _copyReached.Of);
    }

    private void ShowCopyRefusal()
    {
        _copyStripTimer?.Dispose();
        if (_copyStrip is null) return;
        _refusingCopy = true;
        _showingCopyProgress = false;
        _copyStrip.IsVisible = true;
        if (_copyGoOn is not null) _copyGoOn.IsVisible = false;
        if (_copyStop is not null) _copyStop.IsVisible = false;
        if (_copyWords is not null) _copyWords.Text = Str.Get("Common.Grid.CopyTooLarge");
        _copyStripTimer = DispatcherTimer.RunOnce(() =>
        {
            _refusingCopy = false;
            HideCopyStrip();
        }, CopyRefusalTime);
    }

    private void HideCopyStrip()
    {
        _copyStripTimer?.Dispose();
        _copyStripTimer = null;
        _showingCopyProgress = false;
        if (_copyStrip is not null) _copyStrip.IsVisible = false;
    }

    // ── Fitting a column to its words ──────────────────────────────────────

    /// <summary>
    /// Sizes <paramref name="column"/> to its widest words — its header's and its cells' on screen — as a double-click on its
    /// header's edge asks. Its width becomes those pixels, held to its limits.
    /// </summary>
    public void AutoFit(NexaGridColumn column)
    {
        if (column.Grid != this) return;
        double widest = 0;

        if (_headers?.HeaderFor(column) is { } header)
        {
            header.Measure(Size.Infinity);
            widest = header.DesiredSize.Width;
        }

        foreach (var row in RealizedRows)
        {
            if (!row.IsVisible || row.CellFor(column) is not { Content: Control content }) continue;
            content.Measure(Size.Infinity);
            widest = Math.Max(widest, content.DesiredSize.Width + 2);
        }

        if (widest > 0) column.Width = new GridLength(Math.Clamp(Math.Ceiling(widest), column.MinWidth, column.MaxWidth));
    }
}
