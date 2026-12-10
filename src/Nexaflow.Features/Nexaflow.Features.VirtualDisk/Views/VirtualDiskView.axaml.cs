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
/// Draws a <see cref="VirtualDiskViewModel"/>: the "As Disk" inspector. Everything on it binds — the contents are the shared file
/// pane, which takes a tree's keys and orders each folder's entries within it — so nothing is held here.
/// </summary>
[ViewFor(typeof(VirtualDiskViewModel))]
public partial class VirtualDiskView : UserControl
{
    public VirtualDiskView() => InitializeComponent();

    public VirtualDiskView(VirtualDiskViewModel model) : this() => DataContext = model;
}
