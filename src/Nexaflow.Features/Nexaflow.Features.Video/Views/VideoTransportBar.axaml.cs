using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexaflow.Features.Video.ViewModels;

namespace Nexaflow.Features.Video.Views;

/// <summary>
/// The transport bar the tab and the fullscreen window both carry over the same <see cref="VideoViewModel"/>. What is the view's
/// own: the subtitle menu filled as it opens, from the tracks the player has then, and the wheel over the volume stepping it.
/// </summary>
public partial class VideoTransportBar : UserControl
{
    public VideoTransportBar()
    {
        InitializeComponent();
        if (SubtitleButton.Flyout is MenuFlyout subtitles) subtitles.Opening += OnSubtitleMenuOpening;
        VolumeSlider.AddHandler(PointerWheelChangedEvent, OnVolumeWheel, RoutingStrategies.Tunnel);
    }

    private VideoViewModel? ViewModel => DataContext as VideoViewModel;

    /// <summary>The tracks are known only once playback has built them, so they are read again each time the menu opens; each entry
    /// shows its track, the one shown now ticked.</summary>
    private void OnSubtitleMenuOpening(object? sender, EventArgs e)
    {
        if (ViewModel is not { } page || sender is not MenuFlyout menu) return;
        page.RefreshSubtitleTracks();
        menu.Items.Clear();
        foreach (var track in page.SubtitleTracks)
        {
            var entry = new MenuItem
            {
                Header           = track.Label,
                ToggleType       = MenuItemToggleType.Radio,
                GroupName        = "VideoSubtitles",
                IsChecked        = track.IsShown,
                Command          = page.SetSubtitleCommand,
                CommandParameter = track,
            };
            AutomationProperties.SetAutomationId(entry, "Video_SubtitleTrack");
            menu.Items.Add(entry);
        }
    }

    /// <summary>A notch of the wheel over the volume steps it, as the arrow keys do.</summary>
    private void OnVolumeWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0 || ViewModel is not { } page) return;
        page.StepVolume(e.Delta.Y > 0 ? VideoViewModel.VolumeStep : -VideoViewModel.VolumeStep);
        e.Handled = true;
    }
}
