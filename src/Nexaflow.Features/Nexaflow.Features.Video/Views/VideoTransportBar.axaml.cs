using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Features.Video.ViewModels;

namespace Nexaflow.Features.Video.Views;

/// <summary>
/// The transport bar the tab and the fullscreen window both carry over the same <see cref="VideoViewModel"/>. What is the view's
/// own: the subtitle menu's entries, kept to the page's tracks while the bar is in a window — a menu with no entries will not
/// open, and one emptied as it opens closes again, so they are there before it is pressed — and the wheel over the volume
/// stepping it.
/// </summary>
public partial class VideoTransportBar : UserControl
{
    private VideoViewModel? _heard;
    private bool _attached;

    public VideoTransportBar()
    {
        InitializeComponent();

        VolumeSlider.AddHandler(PointerWheelChangedEvent, OnVolumeWheel, RoutingStrategies.Tunnel);
    }

    private VideoViewModel? ViewModel => DataContext as VideoViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        Listen();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _attached = true;
        Listen();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _attached = false;
        Listen();
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>Hears the page's tracks while this is in a window — the fullscreen window's bar goes with its window — and fills the
    /// menu from them.</summary>
    private void Listen()
    {
        var wanted = _attached ? ViewModel : null;
        if (ReferenceEquals(wanted, _heard)) return;
        if (_heard is not null) _heard.SubtitleTracks.CollectionChanged -= OnSubtitleTracksChanged;
        _heard = wanted;
        if (_heard is not null) _heard.SubtitleTracks.CollectionChanged += OnSubtitleTracksChanged;
        FillSubtitleMenu();
    }

    private void OnSubtitleTracksChanged(object? sender, NotifyCollectionChangedEventArgs e) => FillSubtitleMenu();

    private void FillSubtitleMenu()
    {
        if (SubtitleButton.Flyout is not MenuFlyout menu) return;
        menu.Items.Clear();
        if (_heard is not { } page) return;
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
