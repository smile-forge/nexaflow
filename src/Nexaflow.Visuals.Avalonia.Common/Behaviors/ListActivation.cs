using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// Opens a row the way a file list does: double-clicking it, or pressing Enter on the selected one, runs
/// <c>ListActivation.Command</c> with that row as the parameter.
/// </summary>
/// <remarks>
/// For lists drawn from a template with no code-behind of their own — a tool's tile, a resource dictionary. Only a
/// double-click on a row counts, not on a header or the empty space beneath the rows.
/// </remarks>
public static class ListActivation
{
    public static readonly AttachedProperty<ICommand?> CommandProperty =
        AvaloniaProperty.RegisterAttached<ListBox, ICommand?>("Command", typeof(ListActivation));

    public static ICommand? GetCommand(AvaloniaObject element) => element.GetValue(CommandProperty);
    public static void SetCommand(AvaloniaObject element, ICommand? value) => element.SetValue(CommandProperty, value);

    private static readonly EventHandler<TappedEventArgs> DoubleTapped = OnDoubleTapped;
    private static readonly EventHandler<KeyEventArgs> KeyDown = OnKeyDown;

    static ListActivation() => CommandProperty.Changed.AddClassHandler<ListBox>(OnCommandChanged);

    private static void OnCommandChanged(ListBox list, AvaloniaPropertyChangedEventArgs e)
    {
        list.RemoveHandler(InputElement.DoubleTappedEvent, DoubleTapped);
        list.RemoveHandler(InputElement.KeyDownEvent, KeyDown);
        if (e.NewValue is null) return;
        list.AddHandler(InputElement.DoubleTappedEvent, DoubleTapped);
        // A row marks Enter handled once it has selected itself on it, so the list hears handled ones too.
        list.AddHandler(InputElement.KeyDownEvent, KeyDown, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>A double-tap is a primary-button double-click, or a double tap of a finger.</summary>
    private static void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not ListBox list || RowAt(list, e.Source) is not { } row) return;
        e.Handled = Run(list, list.ItemFromContainer(row));
    }

    /// <summary>Enter on the list or one of its rows — not on a control inside a row, whose Enter is its own.</summary>
    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not ListBox { SelectedItem: { } item } list) return;
        if (!ReferenceEquals(e.Source, list) && (e.Source is not Control row || list.IndexFromContainer(row) < 0)) return;
        e.Handled = Run(list, item) || e.Handled;
    }

    /// <summary>The row <paramref name="hit"/> is in, if it is in one of <paramref name="list"/>'s own.</summary>
    private static Control? RowAt(ListBox list, object? hit)
    {
        for (var at = hit as Visual; at is not null && !ReferenceEquals(at, list); at = at.GetVisualParent())
            if (at is Control row && list.IndexFromContainer(row) >= 0) return row;
        return null;
    }

    private static bool Run(ListBox list, object? item)
    {
        if (GetCommand(list) is not { } command || item is null || !command.CanExecute(item)) return false;
        command.Execute(item);
        return true;
    }
}
