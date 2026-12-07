using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexaflow.Features.Images.ViewModels;
using SkiaSharp;

namespace Nexaflow.Features.Images.Views;

/// <summary>A new canvas's size and background: bound to a <see cref="CanvasSetup"/>, which it tells the screen's size in
/// pixels once it is shown on one. Used by Artist's start screen and the New picker's layered-picture options.</summary>
public partial class CanvasSetupView : UserControl
{
    public CanvasSetupView() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (DataContext is not CanvasSetup setup) return;
        var screens = TopLevel.GetTopLevel(this)?.Screens;
        if ((screens?.ScreenFromVisual(this) ?? screens?.Primary) is { } screen)
            setup.UseScreen(new SKSizeI(screen.Bounds.Width, screen.Bounds.Height));
    }
}
