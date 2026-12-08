using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nexaflow.Features.VirtualDisk.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.VirtualDisk.Views;

/// <summary>
/// Draws a <see cref="VirtualDiskViewModel"/>: the "As Disk" inspector. What it holds is only what the controls alone can say —
/// the keys a tree takes in the contents grid (Right and Left to open and close a folder, or step into and out of it), and a
/// column header asking to order the rows, which the page answers by ordering each folder's entries within it.
/// </summary>
[ViewFor(typeof(VirtualDiskViewModel))]
public partial class VirtualDiskView : UserControl
{
    private readonly VirtualDiskViewModel? _model;

    public VirtualDiskView() => InitializeComponent();

    public VirtualDiskView(VirtualDiskViewModel model) : this()
    {
        _model = model;
        DataContext = model;

        // Tunnelled from the view, so the tree's keys are heard before the grid's own: there Left and Right move between cells.
        AddHandler(KeyDownEvent, OnKeyDownToContents, RoutingStrategies.Tunnel);
        Contents.SortRequested += OnSortRequested;
    }

    /// <summary>Right opens the selected folder, or steps into it; Left closes it, or steps out to its folder.</summary>
    private void OnKeyDownToContents(object? sender, KeyEventArgs e)
    {
        if (_model is null || e.KeyModifiers != KeyModifiers.None) return;
        if (e.Source is not Visual source || !(ReferenceEquals(source, Contents) || Contents.IsVisualAncestorOf(source))) return;

        ICommand? command = e.Key switch
        {
            Key.Right => _model.ExpandSelectedCommand,
            Key.Left  => _model.CollapseSelectedCommand,
            _         => null,
        };
        if (command is null || !command.CanExecute(null)) return;

        command.Execute(null);
        e.Handled = true;
    }

    /// <summary>
    /// A header clicked: the page orders each folder's entries by its column — the grid would order the rows as one list and
    /// pull every entry out from under its folder — and the header shows the way it now runs.
    /// </summary>
    private void OnSortRequested(object? sender, NexaGridSortEventArgs e)
    {
        if (_model is null) return;
        e.Handled = true;

        _model.SortContents(e.Direction is null ? null : e.Column.SortKey, e.Direction != ListSortDirection.Descending);
        foreach (var column in Contents.Columns)
            column.SortDirection = ReferenceEquals(column, e.Column) ? e.Direction : null;
    }
}
