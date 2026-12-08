using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Features.Images.ViewModels;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// Borderless full-screen presentation of the current image. Navigation mirrors a photo viewer:
/// Esc leaves (and stops auto-advance, keeping the current image); Space / → / left-click advance;
/// ← / right-click go back; the wheel steps either way. Binds to the same <see cref="ImageViewModel"/> as the tab, so auto-advance
/// stays in sync, and shows the same rendered picture — edits, turns and flips included.
/// </summary>
public partial class FullScreenImageWindow : Window
{
    private readonly ImageViewModel? _vm;

    public FullScreenImageWindow() => InitializeComponent();

    public FullScreenImageWindow(ImageViewModel vm) : this()
    {
        _vm         = vm;
        DataContext = vm;
        vm.Stage.FrameShown += OnFrameShown;
        vm.PropertyChanging += OnPageChanging;
        vm.PropertyChanged  += OnPageChanged;
    }

    /// <summary>Another picture is about to be shown, or a quick look to come or go: what is drawn now is held over it, to dissolve.</summary>
    private void OnPageChanging(object? sender, System.ComponentModel.PropertyChangingEventArgs e)
    {
        if (e.PropertyName is nameof(ImageViewModel.CurrentIndex) or nameof(ImageViewModel.Preview)) Fade.Hold();
    }

    private void OnPageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ImageViewModel.Preview)) Fade.Release();
    }

    private void OnFrameShown()
    {
        Picture.InvalidateVisual();
        Fade.Release();
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Activate();
        Focus();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_vm is not null)
        {
            _vm.Stage.FrameShown -= OnFrameShown;
            _vm.PropertyChanging -= OnPageChanging;
            _vm.PropertyChanged  -= OnPageChanged;
        }
        base.OnClosed(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_vm is null) { base.OnKeyDown(e); return; }
        switch (e.Key)
        {
            case Key.Escape:
                _vm.ExitFullScreen();
                e.Handled = true;
                break;
            case Key.Space or Key.Right or Key.Down:
                _vm.StepNext();
                e.Handled = true;
                break;
            case Key.Left or Key.Up:
                _vm.StepPrevious();
                e.Handled = true;
                break;
            case >= Key.D0 and <= Key.D5 when e.KeyModifiers == KeyModifiers.None:
                _vm.RateCommand.Execute(e.Key - Key.D0);
                e.Handled = true;
                break;
            case >= Key.NumPad0 and <= Key.NumPad5 when e.KeyModifiers == KeyModifiers.None:
                _vm.RateCommand.Execute(e.Key - Key.NumPad0);
                e.Handled = true;
                break;
            case Key.X when e.KeyModifiers == KeyModifiers.None:
                _vm.ToggleRejectCommand.Execute(null);
                e.Handled = true;
                break;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (_vm is not null)
        {
            if (e.InitialPressMouseButton == MouseButton.Left) _vm.StepNext();
            else if (e.InitialPressMouseButton == MouseButton.Right) _vm.StepPrevious();
        }
        base.OnPointerReleased(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (_vm is not null)
        {
            if (e.Delta.Y > 0) _vm.StepPrevious(); else _vm.StepNext();
            e.Handled = true;
        }
        base.OnPointerWheelChanged(e);
    }
}
