using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexaflow.Features.Video.ViewModels;

namespace Nexaflow.Features.Video.Views;

/// <summary>
/// The transport bar the tab and the fullscreen window both carry over the same <see cref="VideoViewModel"/>. What is the view's
/// own: a menu entry picked closes its menu, the subtitle menu reads the tracks again as it opens, and the wheel over the volume
/// steps it.
/// </summary>
public partial class VideoTransportBar : UserControl
{
    public VideoTransportBar()
    {
        InitializeComponent();
        SpeedMenu.AddHandler(Button.ClickEvent, OnMenuEntryClick);
        SubtitleMenu.AddHandler(Button.ClickEvent, OnMenuEntryClick);
        if (SubtitleButton.Flyout is PopupFlyoutBase subtitles) subtitles.Opening += OnSubtitleMenuOpening;
        VolumeSlider.AddHandler(PointerWheelChangedEvent, OnVolumeWheel, RoutingStrategies.Tunnel);
    }

    private VideoViewModel? ViewModel => DataContext as VideoViewModel;

    /// <summary>A menu entry picked closes its menu — once the entry has run its command, which it does after its Click: shut at once,
    /// the entry would leave the window, and its command with it, first.</summary>
    private void OnMenuEntryClick(object? sender, RoutedEventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            SpeedButton.Flyout?.Hide();
            SubtitleButton.Flyout?.Hide();
        });

    private void OnSubtitleMenuOpening(object? sender, EventArgs e) => ViewModel?.RefreshSubtitleTracks();

    /// <summary>A notch of the wheel over the volume steps it, as the arrow keys do.</summary>
    private void OnVolumeWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0 || ViewModel is not { } page) return;
        page.StepVolume(e.Delta.Y > 0 ? VideoViewModel.VolumeStep : -VideoViewModel.VolumeStep);
        e.Handled = true;
    }
}
