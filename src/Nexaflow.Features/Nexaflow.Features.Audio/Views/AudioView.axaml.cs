using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Features.Audio.ViewModels;
using Nexaflow.Features.Common;
using Nexaflow.Visuals.Avalonia.Common;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Features.Audio.Views;

/// <summary>
/// The audio player. Made once for its page and kept until the page closes; while it is in the window the page is on screen, so its
/// arrival and departure are the page's activation (playback resumes, or is retaken from the chrome remote) and deactivation
/// (playback pauses, or carries on in the background). What is the view's own: sliding the drawers shut and open, keeping the lyric
/// at the playhead in view, a lyric line or the waveform played from where it is pressed, the wheel over the volume, and the keys.
/// </summary>
[ViewFor(typeof(AudioViewModel))]
public partial class AudioView : UserControl, IKeyboardHandler, IDisposable
{
    /// <summary>How long a drawer takes to slide, as AudioStyles.axaml's transition has it: a shut drawer leaves the layout after.</summary>
    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(200);

    private bool _loadedOnce;
    private WindowMinimizeWatcher? _minimizeWatcher;

    public AudioView() => InitializeComponent();

    public AudioView(AudioViewModel viewModel) : this()
    {
        ViewModel   = viewModel;
        DataContext = viewModel;

        // The drawers start where the page has them, without sliding there.
        SnapDrawer(SideDrawer, ViewModel.IsPanelOpen);
        SnapDrawer(PlaylistDrawer, ViewModel.IsPlaylistOpen);

        ViewModel.PropertyChanged        += OnViewModelPropertyChanged;
        ViewModel.Lyrics.PropertyChanged += OnLyricsPropertyChanged;
        Waveform.SeekRequested           += OnSeekRequested;
        LyricsList.Tapped                += OnLyricTapped;
        VolumeSlider.AddHandler(PointerWheelChangedEvent, OnVolumeWheel, RoutingStrategies.Tunnel);
    }

    public AudioViewModel ViewModel { get; } = null!;

    // The page is on screen while its view is in the window: the shell hosts only the shown pages.
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        ViewModel.OnActivated();
        _minimizeWatcher ??= WindowMinimizeWatcher.Attach(this, ViewModel.SetRenderSuspended);
        Focus();
        if (_loadedOnce) return;
        _loadedOnce = true;
        await ViewModel.LoadAsync();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        ViewModel.OnDeactivated();
        _minimizeWatcher?.Dispose();
        _minimizeWatcher = null;
        base.OnUnloaded(e);
    }

    // ── IKeyboardHandler: Space plays and pauses, the arrows move the playhead and the volume, Ctrl+arrows skip tracks ──
    // The shell hands the active page its keys from the window, and skips it while a text box — the tag editor's — has the keyboard.

    public bool CanProcessKey(ConsoleKey key, KeyModifiers modifiers) => ActionFor(key, modifiers) is not null;

    public bool ProcessKey(ConsoleKey key, KeyModifiers modifiers)
    {
        if (ActionFor(key, modifiers) is not { } action) return false;
        action();
        return true;
    }

    private Action? ActionFor(ConsoleKey key, KeyModifiers modifiers)
    {
        bool bare = modifiers == KeyModifiers.None, ctrl = modifiers == KeyModifiers.Control;
        var vm = ViewModel;
        return key switch
        {
            ConsoleKey.Spacebar when bare               => () => vm.PlayPauseCommand.Execute(null),
            ConsoleKey.RightArrow when bare             => () => _ = vm.SkipByAsync(AudioViewModel.SkipStep),
            ConsoleKey.LeftArrow when bare              => () => _ = vm.SkipByAsync(-AudioViewModel.SkipStep),
            ConsoleKey.RightArrow when ctrl && vm.HasNext     => () => vm.NextCommand.Execute(null),
            ConsoleKey.LeftArrow when ctrl && vm.HasPrevious  => () => vm.PreviousCommand.Execute(null),
            ConsoleKey.UpArrow when bare                => () => vm.StepVolume(AudioViewModel.VolumeStep),
            ConsoleKey.DownArrow when bare              => () => vm.StepVolume(-AudioViewModel.VolumeStep),
            _                                           => null,
        };
    }

    // ── What the view does with the page's state ──────────────────────────────

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Opening and closing slides; switching Tags ↔ Lyrics while open is an instant swap of the drawer's content.
        if (e.PropertyName == nameof(AudioViewModel.IsPanelOpen))
            SlideDrawer(SideDrawer, ViewModel.IsPanelOpen);
        else if (e.PropertyName == nameof(AudioViewModel.IsPlaylistOpen))
            SlideDrawer(PlaylistDrawer, ViewModel.IsPlaylistOpen);
    }

    private static void SnapDrawer(Border drawer, bool open)
    {
        drawer.Classes.Set("open", open);
        drawer.IsVisible = open;
    }

    /// <summary>Slides <paramref name="drawer"/> open or shut; a shut one leaves the layout — and the keyboard's tab order — once it
    /// has slid, unless it was opened again meanwhile.</summary>
    private static void SlideDrawer(Border drawer, bool open)
    {
        if (open) drawer.IsVisible = true;
        drawer.Classes.Set("open", open);
        if (!open)
            DispatcherTimer.RunOnce(() => { if (!drawer.Classes.Contains("open")) drawer.IsVisible = false; }, SlideDuration);
    }

    /// <summary>The lyric at the playhead kept in view as it moves on; the list makes the line's row first if it has not yet.</summary>
    private void OnLyricsPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LyricsViewModel.ActiveIndex)) return;
        var index = ViewModel.Lyrics.ActiveIndex;
        if (index >= 0 && index < ViewModel.Lyrics.Lines.Count) LyricsList.ScrollIntoView(index);
    }

    private void OnSeekRequested(object? sender, double fraction) => _ = ViewModel.SeekToFractionAsync(fraction);

    private void OnLyricTapped(object? sender, TappedEventArgs e)
    {
        var line = (e.Source as StyledElement)?.DataContext as LyricLineViewModel
                ?? (e.Source as Visual)?.GetVisualAncestors().OfType<StyledElement>().Select(a => a.DataContext).OfType<LyricLineViewModel>().FirstOrDefault();
        if (line is not null) ViewModel.SeekToLineCommand.Execute(line);
    }

    /// <summary>A notch of the wheel over the volume steps it, as the arrow keys do.</summary>
    private void OnVolumeWheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0) return;
        ViewModel.StepVolume(e.Delta.Y > 0 ? AudioViewModel.VolumeStep : -AudioViewModel.VolumeStep);
        e.Handled = true;
    }

    public void Dispose()
    {
        ViewModel.PropertyChanged        -= OnViewModelPropertyChanged;
        ViewModel.Lyrics.PropertyChanged -= OnLyricsPropertyChanged;
        Waveform.SeekRequested           -= OnSeekRequested;
        LyricsList.Tapped                -= OnLyricTapped;
        _minimizeWatcher?.Dispose();
        _minimizeWatcher = null;
    }
}
