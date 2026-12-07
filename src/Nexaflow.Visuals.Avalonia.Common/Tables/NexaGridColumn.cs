using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Metadata;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

/// <summary>
/// A column of a <see cref="NexaGrid"/>: its header, how wide it is, what it sorts by, whether its cells can be edited, and how a
/// cell of it is drawn. A column is a logical child of its grid, so a binding on it reads the grid's data context; an
/// <c>AutomationProperties.AutomationId</c> set on it is its header's.
/// </summary>
public abstract class NexaGridColumn : StyledElement
{
    public static readonly StyledProperty<object?> HeaderProperty =
        AvaloniaProperty.Register<NexaGridColumn, object?>(nameof(Header));

    public static readonly StyledProperty<GridLength> WidthProperty =
        AvaloniaProperty.Register<NexaGridColumn, GridLength>(nameof(Width), new GridLength(100));

    public static readonly StyledProperty<double> MinWidthProperty =
        AvaloniaProperty.Register<NexaGridColumn, double>(nameof(MinWidth), 24);

    public static readonly StyledProperty<double> MaxWidthProperty =
        AvaloniaProperty.Register<NexaGridColumn, double>(nameof(MaxWidth), double.PositiveInfinity);

    public static readonly StyledProperty<bool> CanResizeProperty =
        AvaloniaProperty.Register<NexaGridColumn, bool>(nameof(CanResize), true);

    public static readonly StyledProperty<string?> SortKeyProperty =
        AvaloniaProperty.Register<NexaGridColumn, string?>(nameof(SortKey));

    public static readonly StyledProperty<bool> CanSortProperty =
        AvaloniaProperty.Register<NexaGridColumn, bool>(nameof(CanSort), true);

    public static readonly StyledProperty<ListSortDirection?> SortDirectionProperty =
        AvaloniaProperty.Register<NexaGridColumn, ListSortDirection?>(nameof(SortDirection));

    public static readonly StyledProperty<bool> IsEditableProperty =
        AvaloniaProperty.Register<NexaGridColumn, bool>(nameof(IsEditable));

    public static readonly StyledProperty<bool> NamesRowProperty =
        AvaloniaProperty.Register<NexaGridColumn, bool>(nameof(NamesRow));

    public static readonly StyledProperty<object?> TagProperty =
        AvaloniaProperty.Register<NexaGridColumn, object?>(nameof(Tag));

    public static readonly StyledProperty<bool> CanReorderProperty =
        AvaloniaProperty.Register<NexaGridColumn, bool>(nameof(CanReorder), true);

    public static readonly StyledProperty<ContextMenu?> HeaderContextMenuProperty =
        AvaloniaProperty.Register<NexaGridColumn, ContextMenu?>(nameof(HeaderContextMenu));

    /// <summary>What the header shows: words, or a control of the page's own.</summary>
    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>Pixels, or a share (<c>*</c>, <c>2*</c>) of the room the fixed columns leave. A user's drag makes it pixels.</summary>
    public GridLength Width
    {
        get => GetValue(WidthProperty);
        set => SetValue(WidthProperty, value);
    }

    public double MinWidth
    {
        get => GetValue(MinWidthProperty);
        set => SetValue(MinWidthProperty, value);
    }

    public double MaxWidth
    {
        get => GetValue(MaxWidthProperty);
        set => SetValue(MaxWidthProperty, value);
    }

    /// <summary>Whether its header's right edge can be dragged to resize it.</summary>
    public bool CanResize
    {
        get => GetValue(CanResizeProperty);
        set => SetValue(CanResizeProperty, value);
    }

    /// <summary>
    /// The path of the property the rows are ordered by when its header is clicked — read off each row when the grid sorts
    /// them itself, handed to <see cref="NexaGrid.SortRequestedEvent"/> when the page sorts them.
    /// </summary>
    public string? SortKey
    {
        get => GetValue(SortKeyProperty);
        set => SetValue(SortKeyProperty, value);
    }

    public bool CanSort
    {
        get => GetValue(CanSortProperty);
        set => SetValue(CanSortProperty, value);
    }

    /// <summary>Which way the rows are ordered by this column, shown as a chevron on its header; null while they are not.</summary>
    public ListSortDirection? SortDirection
    {
        get => GetValue(SortDirectionProperty);
        set => SetValue(SortDirectionProperty, value);
    }

    /// <summary>Whether a cell of it opens for editing — F2, Enter on a cell, typing, or a slow second click.</summary>
    public bool IsEditable
    {
        get => GetValue(IsEditableProperty);
        set => SetValue(IsEditableProperty, value);
    }

    /// <summary>
    /// Whether a row is named by its cell in this column — what a screen reader says for the row, and what UI Automation finds
    /// it by. Without one, the first column with <see cref="Text"/> names the row.
    /// </summary>
    public bool NamesRow
    {
        get => GetValue(NamesRowProperty);
        set => SetValue(NamesRowProperty, value);
    }

    /// <summary>Anything the page marks the column with — a group of columns it shows and takes out together, say.</summary>
    public object? Tag
    {
        get => GetValue(TagProperty);
        set => SetValue(TagProperty, value);
    }

    /// <summary>Whether the column can be moved, where its grid lets columns move.</summary>
    public bool CanReorder
    {
        get => GetValue(CanReorderProperty);
        set => SetValue(CanReorderProperty, value);
    }

    /// <summary>The menu a right-click on the column's header opens — a table's actions on the column, say.</summary>
    public ContextMenu? HeaderContextMenu
    {
        get => GetValue(HeaderContextMenuProperty);
        set => SetValue(HeaderContextMenuProperty, value);
    }

    /// <summary>
    /// <paramref name="item"/>'s value in this column as words, read through <see cref="Text"/> whether or not a cell of it is on
    /// screen — what a copy, a typed search and a screen reader read. Null where the column has no <see cref="Text"/>.
    /// </summary>
    public string? TextOf(object? item)
    {
        if (Text is null) return null;
        _reader ??= new TextReader(Text);
        return _reader.Read(item);
    }

    private TextReader? _reader;

    /// <summary>An element holding <see cref="Text"/> over whatever item it is handed, to read the words off it.</summary>
    private sealed class TextReader : StyledElement
    {
        private static readonly StyledProperty<string?> ValueProperty =
            AvaloniaProperty.Register<TextReader, string?>("Value");

        public TextReader(BindingBase text) => Bind(ValueProperty, text);

        public string? Read(object? item)
        {
            DataContext = item;
            return GetValue(ValueProperty);
        }
    }

    /// <summary>
    /// A cell's value as words: what a text column shows and edits, what a screen reader reads from a cell of any column, and
    /// what an edit writes back to when the binding is two-way.
    /// </summary>
    [AssignBinding]
    public BindingBase? Text { get; set; }

    /// <summary>Whether the rows can be ordered by this column.</summary>
    public bool IsSortable => CanSort && !string.IsNullOrEmpty(SortKey);

    /// <summary>The grid it belongs to, while it does.</summary>
    public NexaGrid? Grid { get; internal set; }

    /// <summary>Its place among the grid's columns as they are drawn.</summary>
    public int DisplayIndex { get; internal set; } = -1;

    /// <summary>How wide it is drawn.</summary>
    public double ActualWidth { get; internal set; }

    /// <summary>The cell's content as it is shown: built once for each cell, and kept as the cell's row moves to other rows.</summary>
    protected internal abstract Control BuildContent(NexaGridCell cell);

    /// <summary>The cell's content while it is edited; null where the column has no editor.</summary>
    protected internal virtual Control? BuildEditor(NexaGridCell cell) => null;

    /// <summary>The words an edit ended with, read off the editor <see cref="BuildEditor"/> made.</summary>
    protected internal virtual string? EditedText(Control editor) => null;

    /// <summary>A text box over the cell's words, sized to sit inside the row.</summary>
    protected static TextBox TextEditor(NexaGridCell cell) => new()
    {
        Text = cell.TextValue ?? string.Empty,
        Margin = new Thickness(2, 1),
        Padding = new Thickness(6, 1),
        MinHeight = 0,
        VerticalAlignment = VerticalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Center,
    };

    internal ColumnSpec Spec => Width.GridUnitType switch
    {
        GridUnitType.Star => ColumnSpec.Star(Width.Value, MinWidth, MaxWidth),
        _ => ColumnSpec.Pixels(Width.IsAbsolute ? Width.Value : 100, MinWidth, MaxWidth),
    };

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == WidthProperty || change.Property == MinWidthProperty || change.Property == MaxWidthProperty)
            Grid?.OnColumnWidthChanged();
        else if (change.Property == HeaderProperty || change.Property == SortDirectionProperty || change.Property == SortKeyProperty
                 || change.Property == CanSortProperty || change.Property == CanResizeProperty
                 || change.Property == HeaderContextMenuProperty)
            Grid?.OnColumnHeaderChanged(this);
    }
}

/// <summary>A column whose cells show <see cref="NexaGridColumn.Text"/> as words, and edit it in a text box.</summary>
public class NexaGridTextColumn : NexaGridColumn
{
    protected internal override Control BuildContent(NexaGridCell cell)
    {
        var text = new TextBlock { Margin = new Thickness(8, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = global::Avalonia.Media.TextTrimming.CharacterEllipsis };
        if (Text is { } binding) text.Bind(TextBlock.TextProperty, binding);
        return text;
    }

    protected internal override Control? BuildEditor(NexaGridCell cell)
        => TextEditor(cell);

    protected internal override string? EditedText(Control editor) => (editor as TextBox)?.Text;
}

/// <summary>
/// A column whose cells are drawn by <see cref="CellTemplate"/> over the row's item, and edited, where it can be, in
/// <see cref="EditTemplate"/> — or in a text box over <see cref="NexaGridColumn.Text"/> when it has none.
/// </summary>
public class NexaGridTemplateColumn : NexaGridColumn
{
    public static readonly StyledProperty<IDataTemplate?> CellTemplateProperty =
        AvaloniaProperty.Register<NexaGridTemplateColumn, IDataTemplate?>(nameof(CellTemplate));

    public static readonly StyledProperty<IDataTemplate?> EditTemplateProperty =
        AvaloniaProperty.Register<NexaGridTemplateColumn, IDataTemplate?>(nameof(EditTemplate));

    [Content]
    public IDataTemplate? CellTemplate
    {
        get => GetValue(CellTemplateProperty);
        set => SetValue(CellTemplateProperty, value);
    }

    /// <summary>
    /// The cell while it is edited. Its controls write through their own bindings; the grid's
    /// <see cref="NexaGrid.CellEditEndingEvent"/> says whether the edit was committed or cancelled.
    /// </summary>
    public IDataTemplate? EditTemplate
    {
        get => GetValue(EditTemplateProperty);
        set => SetValue(EditTemplateProperty, value);
    }

    protected internal override Control BuildContent(NexaGridCell cell)
        => CellTemplate?.Build(cell.DataContext) ?? new TextBlock();

    protected internal override Control? BuildEditor(NexaGridCell cell)
    {
        if (EditTemplate is { } template) return template.Build(cell.DataContext);
        return Text is null
            ? null
            : TextEditor(cell);
    }

    protected internal override string? EditedText(Control editor) => (editor as TextBox)?.Text;
}
