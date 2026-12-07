using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Nexaflow.Visuals.Avalonia.Common.Tables.Automation;
using Avalonia.Threading;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

/// <summary>
/// One cell of a <see cref="NexaGridRow"/>: its column's content over the row's item, made once and kept as the row is moved to
/// other items, swapped for the column's editor while it is edited. It carries the cell's value as words
/// (<see cref="TextValue"/>) for UI Automation, and, while an edit is written back, the two-way end of the column's binding.
/// </summary>
[PseudoClasses(":current", ":selected", ":editing", ":motion")]
public class NexaGridCell : ContentControl
{
    public static readonly DirectProperty<NexaGridCell, string?> TextValueProperty =
        AvaloniaProperty.RegisterDirect<NexaGridCell, string?>(nameof(TextValue), c => c.TextValue, (c, v) => c.TextValue = v);

    // The two-way end an edit writes through — bound to the column's Text only while an edit is written back.
    private static readonly StyledProperty<string?> WrittenProperty =
        AvaloniaProperty.Register<NexaGridCell, string?>("Written");

    private Control? _shown;   // the column's content, kept while an editor stands in for it

    internal NexaGridCell(NexaGridColumn column)
    {
        Column = column;
        if (column.Text is { } text) Bind(TextValueProperty, text);
        _shown = column.BuildContent(this);
        Content = _shown;
    }

    public NexaGridColumn Column { get; }

    /// <summary>The row the cell is in.</summary>
    public NexaGridRow? Row { get; internal set; }

    /// <summary>The cell's value as words, from its column's <see cref="NexaGridColumn.Text"/>; null where the column has none.</summary>
    public string? TextValue
    {
        get;
        set => SetAndRaise(TextValueProperty, ref field, value);
    }

    /// <summary>The cell's value as words: <see cref="TextValue"/>, else the first words its content shows.</summary>
    internal string? Words => TextValue is { Length: > 0 } text ? text : GridWords.First(_shown);

    /// <summary>Whether the cell is open for editing.</summary>
    public bool IsEditing { get; private set; }

    /// <summary>The editor standing in for the content while the cell is edited.</summary>
    public Control? Editor => IsEditing ? Content as Control : null;

    internal void SetCurrent(bool current) => PseudoClasses.Set(":current", current);

    internal void SetSelected(bool selected) => PseudoClasses.Set(":selected", selected);

    internal void SetMotion(bool motion) => PseudoClasses.Set(":motion", motion);

    /// <summary>
    /// Shows the cell <paramref name="x"/> across from where it now stands, then lets it slide home — after its column moved,
    /// so the eye follows the column rather than seeing it jump.
    /// </summary>
    internal void SlideFrom(double x)
    {
        if (Math.Abs(x) < 0.5) return;
        Transitions = [];
        RenderTransform = NexaGrid.Offset(x, 0);
        Dispatcher.UIThread.Post(() =>
        {
            ClearValue(TransitionsProperty);
            RenderTransform = NexaGrid.Offset(0, 0);
        }, DispatcherPriority.Render);
    }

    /// <summary>Puts the column's editor in place of the content; false where the column has none.</summary>
    internal bool OpenEditor()
    {
        if (IsEditing || Column.BuildEditor(this) is not { } editor) return false;
        IsEditing = true;
        Content = editor;
        PseudoClasses.Set(":editing", true);
        return true;
    }

    /// <summary>Puts the content back.</summary>
    internal void CloseEditor()
    {
        if (!IsEditing) return;
        IsEditing = false;
        Content = _shown;
        PseudoClasses.Set(":editing", false);
    }

    /// <summary>
    /// Writes <paramref name="text"/> back through the column's <see cref="NexaGridColumn.Text"/> binding — which reaches the item
    /// only where that binding is two-way; a one-way column's edits are the page's to take, from the grid's edit event.
    /// </summary>
    internal void WriteBack(string? text)
    {
        if (Column.Text is not { } binding) return;
        var expression = Bind(WrittenProperty, binding);
        try
        {
            SetValue(WrittenProperty, text);
        }
        finally
        {
            expression.Dispose();
            ClearValue(WrittenProperty);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new NexaGridCellAutomationPeer(this);
}

/// <summary>The words a control shows, for a header or a cell that has none of its own to say.</summary>
internal static class GridWords
{
    /// <summary>The first words shown in <paramref name="within"/>: a visible text block's text, top of the tree first.</summary>
    public static string? First(Visual? within)
    {
        if (within is null || within is Control { IsVisible: false }) return null;
        if (within is TextBlock { Text: { Length: > 0 } text }) return text;
        foreach (var child in within.GetVisualChildren())
            if (First(child) is { } found) return found;
        return null;
    }
}
