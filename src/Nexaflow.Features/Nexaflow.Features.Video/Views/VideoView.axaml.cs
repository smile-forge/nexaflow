using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Nexaflow.Features.Common;
using Nexaflow.Features.Video.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Features.Video.Views;

/// <summary>
/// The video page. Made once for its page and kept until the page closes; while it is in the window the page is on screen, so its
/// arrival opens the video the first time and its departure pauses it. What is the view's own: the player's keys, a double-click on
/// the picture going fullscreen, the scene the playhead is in kept in view in the strip, and the fullscreen window — a second
/// window over the same page, painting the same frames, so nothing is handed over between them.
/// </summary>
[ViewFor(typeof(VideoViewModel))]
public partial class VideoView : UserControl, IKeyboardHandler, IDisposable
{
    private FullScreenVideoWindow? _fullScreen;
    private bool _loadedOnce;

    public VideoView() => InitializeComponent();

    public VideoView(VideoViewModel viewModel) : this()
    {
        ViewModel   = viewModel;
        DataContext = viewModel;

        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        ClickCatcher.AddHandler(DoubleTappedEvent, OnPictureDoubleTapped, handledEventsToo: true);
    }

    public VideoViewModel ViewModel { get; } = null!;

    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        ViewModel.OnActivated();
        Focus();
        if (_loadedOnce) return;
        _loadedOnce = true;
        await ViewModel.EnsureLoadedAsync();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        ViewModel.OnDeactivated();
        CloseFullScreen();
        base.OnUnloaded(e);
    }

    // ── IKeyboardHandler: the shell hands the active page its keys, and skips it while a text box has the keyboard ──

    public bool CanProcessKey(ConsoleKey key, KeyModifiers modifiers) => VideoKeys.ActionFor(ViewModel, key, modifiers) is not null;

    public bool ProcessKey(ConsoleKey key, KeyModifiers modifiers)
    {
        if (VideoKeys.ActionFor(ViewModel, key, modifiers) is not { } action) return false;
        action();
        return true;
    }

    // ── What the view does with the page's state ──────────────────────────────

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(VideoViewModel.IsFullScreen):
                if (ViewModel.IsFullScreen) OpenFullScreen();
                else CloseFullScreen();
                break;
            case nameof(VideoViewModel.CurrentKeyframe) when ViewModel.CurrentKeyframe is { } scene:
                KeyframeList.ContainerFromItem(scene)?.BringIntoView();
                break;
        }
    }

    private void OnPictureDoubleTapped(object? sender, TappedEventArgs e)
    {
        ViewModel.ToggleFullScreenCommand.Execute(null);
        e.Handled = true;
    }

    private void OpenFullScreen()
    {
        if (_fullScreen is not null || TopLevel.GetTopLevel(this) is not Window owner) return;

        _fullScreen = new FullScreenVideoWindow(ViewModel);
        _fullScreen.Closed += (_, _) =>
        {
            _fullScreen = null;
            if (ViewModel.IsFullScreen) ViewModel.ExitFullScreen();   // closed via Alt+F4 etc.
        };
        _fullScreen.Show(owner);
    }

    private void CloseFullScreen()
    {
        if (_fullScreen is null) return;
        var window = _fullScreen;
        _fullScreen = null;
        window.Close();
    }

    public void Dispose()
    {
        CloseFullScreen();
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }
}
