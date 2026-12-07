using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using ComposedPayload = Nexaflow.Interaction.ComposedPayload;
using Nexaflow.Interaction.Grid;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

public partial class NexaGrid
{
    public static readonly StyledProperty<bool> CanCopyRowsProperty =
        AvaloniaProperty.Register<NexaGrid, bool>(nameof(CanCopyRows));

    /// <summary>
    /// Whether the copy keys put the selection on the clipboard as tab-separated text — a row a line, a column a field — which a
    /// spreadsheet pastes into cells. Off where the copy keys mean something else on the page, as a file list's copy the files.
    /// </summary>
    public bool CanCopyRows
    {
        get => GetValue(CanCopyRowsProperty);
        set => SetValue(CanCopyRowsProperty, value);
    }

    // ── Typing to find a row ───────────────────────────────────────────────

    /// <summary>How long typing may pause and still be one word looked for: the reader's typing rhythm, not a deadline.</summary>
    private static readonly TimeSpan TypingPause = TimeSpan.FromSeconds(1);

    private readonly StringBuilder _typed = new();
    private DateTime _typedAt;

    /// <summary>
    /// Letters typed into a grid of rows go to the first row after the keyboard's whose name begins with them, as Explorer's
    /// list does: typed quickly they spell one word; the same letter again steps on to the next row it begins. Returns whether
    /// it found one.
    /// </summary>
    public bool FindByTyping(string text)
    {
        if (NamingColumn is not { } naming || _rows.Count == 0 || string.IsNullOrEmpty(text)) return false;

        var now = DateTime.UtcNow;
        if (now - _typedAt > TypingPause) _typed.Clear();
        _typedAt = now;
        _typed.Append(text);

        var word = _typed.ToString();
        // One letter pressed again and again steps through the rows it begins, rather than spelling "ss".
        var stepping = word.Length > 1 && word.All(c => char.ToUpperInvariant(c) == char.ToUpperInvariant(word[0]));
        var sought = stepping ? word[..1] : word;
        var from = Math.Max(0, _selection.Current.Row) + (sought.Length == 1 ? 1 : 0);

        for (var step = 0; step < _rows.Count; step++)
        {
            var index = (from + step) % _rows.Count;
            if (naming.TextOf(ItemAt(index)) is not { } name || !name.StartsWith(sought, StringComparison.CurrentCultureIgnoreCase)) continue;

            _selection.Select(new GridCell(index, Math.Max(0, _selection.Current.Column)));
            ScrollIntoView(index);
            return true;
        }
        return false;
    }

    // ── Copying ────────────────────────────────────────────────────────────

    /// <summary>
    /// What is selected as tab-separated text, in the order the grid shows it: the selected rows' every column; the selected
    /// columns of every row; or, where cells are selected, the rows and columns they span, a cell not picked left empty. Each
    /// value is its column's words for it; tabs and line breaks inside a value are spaced out, so a value stays one field.
    /// Null when nothing is selected.
    /// </summary>
    public string? SelectionAsText()
    {
        IEnumerable<int> rows;
        IReadOnlyList<NexaGridColumn> columns;
        Func<int, int, bool> picked;

        switch (_selection.Unit)
        {
            case GridSelectionUnit.Row when !_selection.Rows.IsEmpty:
                rows = _selection.Rows.Indexes();
                columns = _columns;
                picked = (_, _) => true;
                break;
            case GridSelectionUnit.Column when !_selection.Columns.IsEmpty:
                rows = Enumerable.Range(0, _rows.Count);
                columns = [.. _selection.Columns.Indexes().Select(i => _columns[i])];
                picked = (_, _) => true;
                break;
            case GridSelectionUnit.Cell when _selection.Cells.Count > 0:
                var spanned = new IndexRanges();
                var across = new IndexRanges();
                foreach (var block in _selection.Cells)
                {
                    spanned.Add(block.Rows.First, block.Rows.Last);
                    across.Add(block.Columns.First, block.Columns.Last);
                }
                rows = spanned.Indexes();
                columns = [.. across.Indexes().Select(i => _columns[i])];
                picked = _selection.IsCellSelected;
                break;
            default:
                return null;
        }

        var text = new StringBuilder();
        foreach (var row in rows)
        {
            if (text.Length > 0) text.Append(Environment.NewLine);
            var item = ItemAt(row);
            for (var c = 0; c < columns.Count; c++)
            {
                if (c > 0) text.Append('\t');
                if (!picked(row, columns[c].DisplayIndex)) continue;
                text.Append(Field(columns[c].TextOf(item)));
            }
        }
        return text.ToString();
    }

    private static string Field(string? value) => value is null ? "" : value.Replace('\t', ' ').Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ');

    private bool TryCopy(KeyEventArgs e)
    {
        if (!CanCopyRows || !IsCopyKey(e) || SelectionAsText() is not { } text) return false;
        _ = ClipboardRouter.Write(this, ComposedPayload.OfText(text));
        return true;
    }

    /// <summary>The platform's copy keys; Ctrl+C where it names none.</summary>
    private static bool IsCopyKey(KeyEventArgs e)
        => Application.Current?.PlatformSettings?.HotkeyConfiguration.Copy is { Count: > 0 } copy
            ? copy.Any(gesture => gesture.Matches(e))
            : e.Key == Key.C && e.KeyModifiers == KeyModifiers.Control;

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
