using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Nexaflow.Features.WindowsRegistry.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Layout;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.WindowsRegistry.Views;

/// <summary>
/// Draws a <see cref="RegistryViewModel"/>: the registry browser. What it holds here is only what the grid and the tree
/// can't bind — which row a pointer is over, and keeping a key or value the page went to on screen.
/// </summary>
[ViewFor(typeof(RegistryViewModel))]
public partial class RegistryView : UserControl
{
    public RegistryView() => InitializeComponent();

    public RegistryView(RegistryViewModel model) : this() => DataContext = model;

    private RegistryViewModel? Model => DataContext as RegistryViewModel;

    /// <summary>A key the page went to — a crumb, a search hit, a tool — is brought into view, however deep it is.</summary>
    private void OnKeySelected(object? sender, SelectionChangedEventArgs e)
    {
        if (Model is { SelectedNode: { } node } model)
            VirtualTreeScroll.BringIntoView(KeyTree, model.TrailTo(node));
    }

    /// <summary>A value the page selected — the one a search matched — is scrolled to.</summary>
    private void OnValueSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (ValueList.SelectedItem is { } value)
            ValueList.ScrollIntoView(value, null);
    }

    /// <summary>A right-click acts on the row under it, as regedit's does: the row is selected before the menu opens.</summary>
    private void OnValueContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (RowUnder(e.Source) is { } value)
            ValueList.SelectedItem = value;
    }

    /// <summary>Double-clicking a value modifies it; a double-click on a header or below the rows does nothing.</summary>
    private void OnValueDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (RowUnder(e.Source) is { } value && Model?.EditValueCommand is { } edit && edit.CanExecute(value))
            edit.Execute(value);
    }

    private RegistryValue? RowUnder(object? source) =>
        source is StyledElement hit && PointerMenus.ItemUnder<DataGridRow>(hit, ValueList) is { DataContext: RegistryValue value }
            ? value
            : null;
}
