using System.Collections;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using HeldKeys = Avalonia.Input.KeyModifiers;
using Avalonia.Controls.Primitives;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// Lets a list or tree be copied: the platform's copy keys (Ctrl+C) and a right-click Copy put the selected rows on the
/// clipboard, one line each, in the order the list shows them. A row says what it copies as through
/// <see cref="IClipboardText"/>; anything else copies as its <c>ToString()</c>.
/// </summary>
/// <remarks>
/// A list's rows are drawn by templates, so their text cannot be selected the way a text box's can — this is the way
/// a reader gets it out instead. <c>behaviors:ListCopy.Enabled="True"</c> on a <see cref="ListBox"/> or a
/// <see cref="TreeView"/>.
/// </remarks>
public static class ListCopy
{
    public static readonly AttachedProperty<bool> EnabledProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Enabled", typeof(ListCopy));

    public static bool GetEnabled(AvaloniaObject element) => element.GetValue(EnabledProperty);
    public static void SetEnabled(AvaloniaObject element, bool value) => element.SetValue(EnabledProperty, value);

    /// <summary>What a list being copied holds: its Copy, which its menu and its keys both run.</summary>
    private sealed class Copying(Control list)
    {
        public RelayCommand Copy { get; } = new(() => CopySelection(list), () => GetEnabled(list) && Selected(list).Count > 0);
    }

    private static readonly AttachedProperty<Copying?> CopyingProperty =
        AvaloniaProperty.RegisterAttached<Control, Copying?>("Copying", typeof(ListCopy));

    static ListCopy() => EnabledProperty.Changed.AddClassHandler<Control>(OnEnabledChanged);

    /// <summary>The Copy <paramref name="list"/> runs from its menu and its keys, once copying is enabled on it.</summary>
    public static ICommand? CopyCommandOf(Control list) => list.GetValue(CopyingProperty)?.Copy;

    private static void OnEnabledChanged(Control control, AvaloniaPropertyChangedEventArgs e)
    {
        if (control is not (ListBox or TreeView)) return;

        var copying = control.GetValue(CopyingProperty);
        if (copying is null && e.GetNewValue<bool>())
        {
            copying = new Copying(control);
            control.SetValue(CopyingProperty, copying);
            control.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Bubble);
            control.AddHandler(SelectingItemsControl.SelectionChangedEvent, (_, _) => copying.Copy.NotifyCanExecuteChanged());
            control.ContextMenu ??= Menu(copying.Copy);
        }
        copying?.Copy.NotifyCanExecuteChanged();
    }

    private static ContextMenu Menu(ICommand copy) => new()
    {
        Items = { new MenuItem { Header = Str.Get("Common.List.Copy"), Command = copy, InputGesture = new KeyGesture(Key.C, HeldKeys.Control) } },
    };

    private static void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Control list || !GetEnabled(list) || !IsCopyKey(list, e)) return;
        if (SelectionText(list) is null) return;
        CopySelection(list);
        e.Handled = true;
    }

    /// <summary>The platform's copy keys; Ctrl+C where it names none.</summary>
    private static bool IsCopyKey(Control list, KeyEventArgs e)
        => Application.Current?.PlatformSettings?.HotkeyConfiguration.Copy is { Count: > 0 } copy
            ? copy.Any(gesture => gesture.Matches(e))
            : e.Key == Key.C && e.KeyModifiers == HeldKeys.Control;

    private static void CopySelection(Control list)
    {
        if (SelectionText(list) is { } text) _ = ClipboardRouter.Write(list, ComposedPayload.OfText(text));
    }

    /// <summary>What a copy of <paramref name="list"/> puts on the clipboard — its selected rows, a line each, in the order
    /// the list shows them — or null when nothing is selected.</summary>
    public static string? SelectionText(object list)
    {
        var rows = Selected(list);
        return rows.Count == 0 ? null : string.Join(Environment.NewLine, rows.Select(TextOf));
    }

    /// <summary>The selected rows in the order the list shows them, not the order they were picked.</summary>
    private static IReadOnlyList<object> Selected(object sender) => sender switch
    {
        ListBox list when !list.SelectionMode.HasFlag(SelectionMode.Multiple) => list.SelectedItem is { } one ? [one] : [],
        ListBox list => [.. Ordered(list.Items, list.SelectedItems)],
        TreeView tree => tree.SelectedItem is { } item ? [item] : [],
        _ => [],
    };

    private static IEnumerable<object> Ordered(IEnumerable items, IList? selected)
    {
        var picked = new HashSet<object>((selected ?? Array.Empty<object>()).Cast<object>());
        return items.Cast<object>().Where(picked.Contains);
    }

    /// <summary>What one row copies as.</summary>
    public static string TextOf(object item) => item is IClipboardText text ? text.ClipboardText : item.ToString() ?? "";
}
