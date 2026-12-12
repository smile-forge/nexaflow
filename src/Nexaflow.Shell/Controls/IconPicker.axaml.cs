using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;

using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nexaflow.Icons;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// Search and pick an icon from every set <see cref="IconCatalog"/> holds. <see cref="SelectedIcon"/> binds two-way, and is null while there is nothing to pick for. Set
/// <see cref="AutomationPrefix"/> to the owner's prefix: the search box is <c>{prefix}_Search</c>, the set chips <c>{prefix}_SetAll</c> /
/// <c>_SetEmoji</c> / <c>_SetFluent</c> / <c>_SetFluentFilled</c>, and each icon <c>{prefix}_Icon_{Set}_{Name}</c>.
/// </summary>
public partial class IconPicker : UserControl
{
    private const double CellWidth = 40;

    /// <summary>The width a vertical scroll bar takes, left free so a full row never needs a horizontal one.</summary>
    private const double ScrollBarAllowance = 14;

    public static readonly StyledProperty<IconRef?> SelectedIconProperty =
        AvaloniaProperty.Register<IconPicker, IconRef?>(nameof(SelectedIcon), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<string> AutomationPrefixProperty =
        AvaloniaProperty.Register<IconPicker, string>(nameof(AutomationPrefix), "IconPicker");

    public IconPicker()
    {
        InitializeComponent();
        Root.DataContext = ViewModel;
        ViewModel.Picked += icon => SelectedIcon = icon;
        IconGrid.AddHandler(KeyDownEvent, OnIconGridKeyDown, RoutingStrategies.Bubble);
        IconGrid.AddHandler(GotFocusEvent, OnIconGridFocus, RoutingStrategies.Bubble);
    }

    public IconPickerViewModel ViewModel { get; } = new();

    public IconRef? SelectedIcon
    {
        get => GetValue(SelectedIconProperty);
        set => SetValue(SelectedIconProperty, value);
    }

    public string AutomationPrefix
    {
        get => GetValue(AutomationPrefixProperty);
        set => SetValue(AutomationPrefixProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedIconProperty) ViewModel.Selected = SelectedIcon ?? default;
        else if (change.Property == AutomationPrefixProperty) ViewModel.AutomationPrefix = AutomationPrefix;
    }

    /// <summary>Puts the caret in the search box, for a host that opens straight into searching.</summary>
    public void FocusSearch() => Search.FocusInput();

    private void OnIconGridSizeChanged(object? sender, SizeChangedEventArgs e)
        => ViewModel.Columns = Math.Max(1, (int)((e.NewSize.Width - ScrollBarAllowance - 2) / CellWidth));

    /// <summary>
    /// The grid's keys, from the cell the keyboard is on: the arrows, Page Up and Down, Home and End (with Ctrl, the grid's ends). Only the
    /// rows in view are made, so the row a key goes to is scrolled into view, and made, before its cell takes the focus.
    /// </summary>
    private void OnIconGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _keyboardCell < 0) return;
        var ctrl = e.KeyModifiers == KeyModifiers.Control;
        if (e.KeyModifiers != KeyModifiers.None && !ctrl) return;

        GridMove? move = e.Key switch
        {
            Key.Left     when !ctrl => GridMove.Left,
            Key.Right    when !ctrl => GridMove.Right,
            Key.Up       when !ctrl => GridMove.Up,
            Key.Down     when !ctrl => GridMove.Down,
            Key.PageUp   when !ctrl => GridMove.PageUp,
            Key.PageDown when !ctrl => GridMove.PageDown,
            Key.Home                => ctrl ? GridMove.First : GridMove.RowStart,
            Key.End                 => ctrl ? GridMove.Last : GridMove.RowEnd,
            _                       => null,
        };
        if (move is not { } m) return;

        var rowsInView = (int)Math.Max(1, (IconGrid.Parent as Control)?.Bounds.Height / CellWidth ?? 1);
        var to = ViewModel.CellAlong(_keyboardCell, m, rowsInView);
        e.Handled = to >= 0 && FocusCell(to);
    }

    /// <summary>
    /// The cell the keyboard is on, by its place among the matches, noted as a cell takes the focus: the grid makes and remakes its rows'
    /// buttons as it scrolls and as its width settles, so the button holding the focus may already show another cell, or none.
    /// </summary>
    private int _keyboardCell = -1;

    private void OnIconGridFocus(object? sender, FocusChangedEventArgs e)
    {
        if ((e.Source as Control)?.DataContext is IconCell cell) _keyboardCell = IndexOf(cell);
    }

    private int IndexOf(IconCell cell)
    {
        var cells = ViewModel.Cells;
        for (var i = 0; i < cells.Count; i++)
            if (ReferenceEquals(cells[i], cell)) return i;
        return -1;
    }

    /// <summary>The cell at <paramref name="index"/> scrolled into view, made, and given the focus. Returns whether it took it.</summary>
    private bool FocusCell(int index)
    {
        var width = Math.Max(1, ViewModel.Columns);
        var (row, column) = (index / width, index % width);

        // The scroll viewer holds the list from outside, so the view it moves to reaches the rows' panel a layout pass later.
        IconGrid.ScrollIntoView(row);
        Control? container = null;
        for (var pass = 0; pass < 3 && (container = IconGrid.ContainerFromIndex(row)) is null; pass++) UpdateLayout();
        if (container?.GetVisualDescendants().OfType<ItemsControl>().FirstOrDefault() is not { } cells) return false;
        cells.UpdateLayout();
        if (cells.ContainerFromIndex(column)?.GetVisualDescendants().OfType<Button>().FirstOrDefault() is not { } button
            || !button.Focus(NavigationMethod.Directional)) return false;
        _keyboardCell = index;
        return true;
    }
}
