using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Nexaflow.Features.Video.ViewModels;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Features.Video.Views;

/// <summary>
/// The video over the whole display. It is bound to the same <see cref="VideoViewModel"/> as the tab and paints the same decoded
/// frames — no player or surface is handed over, so playback runs on uninterrupted. The player's keys work here too, Esc leaving;
/// a double-click goes back to the tab. While the video plays and the pointer rests, the transport bar fades and the pointer
/// hides, so nothing stands over the picture; a move of the pointer brings both back.
/// </summary>
public partial class FullScreenVideoWindow : Window
{
    /// <summary>How long the pointer rests before the controls get out of the way.</summary>
    private static readonly TimeSpan IdleAfter = TimeSpan.FromSeconds(2.5);

    private readonly VideoViewModel? _vm;
    private readonly DispatcherTimer _idle;

    public FullScreenVideoWindow()
    {
        InitializeComponent();
        _idle = new DispatcherTimer { Interval = IdleAfter };
        _idle.Tick += (_, _) => Rest();
    }

    public FullScreenVideoWindow(VideoViewModel vm) : this()
    {
        _vm         = vm;
        DataContext = vm;
        vm.PropertyChanged += OnPageChanged;
        ClickCatcher.AddHandler(DoubleTappedEvent, OnPictureDoubleTapped, handledEventsToo: true);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        Activate();
        Focus();
        Wake();
    }

    protected override void OnClosed(EventArgs e)
    {
        _idle.Stop();
        if (_vm is not null) _vm.PropertyChanged -= OnPageChanged;
        // A closed window keeps its content, so its transport bar would go on hearing the page's tracks; without the page, it lets go.
        DataContext = null;
        base.OnClosed(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_vm is not null && e.KeyModifiers == Avalonia.Input.KeyModifiers.None && VideoKeys.ConsoleKeyOf(e.Key) is { } key
            && VideoKeys.ActionFor(_vm, key, KeyModifiers.None) is { } action)
        {
            action();
            Wake();
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        Wake();
        base.OnPointerMoved(e);
    }

    private void OnPictureDoubleTapped(object? sender, TappedEventArgs e)
    {
        _vm?.ExitFullScreen();
        e.Handled = true;
    }

    /// <summary>Paused, the controls stay; playing, they go once the pointer has rested a while.</summary>
    private void OnPageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(VideoViewModel.IsPlaying)) Wake();
    }

    /// <summary>Shows the controls and the pointer, and starts the wait before they go again — while the video plays.</summary>
    private void Wake()
    {
        Stage.Classes.Set("idle", false);
        Cursor = Cursor.Default;
        _idle.Stop();
        if (_vm is { IsPlaying: true }) _idle.Start();
    }

    private void Rest()
    {
        _idle.Stop();
        if (_vm is not { IsPlaying: true }) return;
        Stage.Classes.Set("idle", true);
        Cursor = new Cursor(StandardCursorType.None);
    }
}
