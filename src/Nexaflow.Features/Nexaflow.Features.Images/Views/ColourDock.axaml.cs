using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Nexaflow.Features.Images.ViewModels;

namespace Nexaflow.Features.Images.Views;

/// <summary>The colour beside the canvas and its palette (<see cref="PictureColours"/>): a right-click on a palette colour takes it off.</summary>
public partial class ColourDock : UserControl
{
    public ColourDock()
    {
        InitializeComponent();
        PaletteList.AddHandler(PointerReleasedEvent, PaletteReleased, RoutingStrategies.Tunnel);
    }

    private void PaletteReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Right || DataContext is not PictureColours colours) return;
        if ((e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not { DataContext: PaletteColour colour }) return;
        if (colours.RemoveCommand.CanExecute(colour)) colours.RemoveCommand.Execute(colour);
        e.Handled = true;
    }
}
