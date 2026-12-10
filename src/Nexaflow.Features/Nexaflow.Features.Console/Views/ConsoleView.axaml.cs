using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexaflow.Features.Console.ViewModels;
using Nexaflow.Interaction;
using Nexaflow.IO.Terminal;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Console.Views;

/// <summary>
/// Draws a <see cref="ConsoleViewModel"/>: the Console page. Everything is bound; what is here is what only the controls can say — the
/// terminal taking the keyboard when the page opens and whenever a card over it closes, the value box taking it when the variable editor
/// opens, Ctrl+wheel zooming wherever the pointer is over the page, and files dropped on the terminal typed in as their paths.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes; the view-model, and the shell with it, is let
/// go of when the shell lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(ConsoleViewModel))]
public partial class ConsoleView : UserControl, IDropTarget, IDisposable
{
    private static readonly string[] DroppedKinds = [DragKinds.Files, DragKinds.FileContents];

    private ConsoleViewModel? _model;
    public ConsoleView() => InitializeComponent();

    internal ConsoleView(ConsoleViewModel model) : this()
    {
        _model      = model;
        DataContext = model;
        model.PropertyChanged += OnModelPropertyChanged;

        // Ctrl+wheel zooms wherever it is over the page; a plain wheel goes on to what is under it.
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
    }

    /// <summary>The page closed: the console lets go of its shell.</summary>
    public void Dispose()
    {
        if (_model is null) return;
        RemoveHandler(PointerWheelChangedEvent, OnWheel);
        _model.PropertyChanged -= OnModelPropertyChanged;
        _model.Dispose();
        _model = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>The page is on screen: the terminal takes the keyboard, so what is typed goes to the shell.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Terminal.Focus();
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_model is { } model && model.Zoom.TryWheel(e)) e.Handled = true;
    }

    /// <summary>The variable editor takes the keyboard into its value box as it opens; the terminal takes it back as either card closes.</summary>
    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_model is not { } model) return;
        if (e.PropertyName is nameof(ConsoleViewModel.EnvEditVisible) or nameof(ConsoleViewModel.EnvPickerVisible))
            Dispatcher.UIThread.Post(() =>
            {
                if (model.EnvEditVisible) EnvEditValueBox.Focus();
                else if (!model.EnvPickerVisible) Terminal.Focus();
            }, DispatcherPriority.Input);
    }

    // ── A file dragged out of the Files panel ─────────────────────────────

    // ── Files dropped on the terminal ─────────────────────────────────────

    public IReadOnlyList<string> AcceptedKinds => DroppedKinds;

    /// <summary>The terminal takes files as their paths, typed. The panels beside it do not: the Files panel is where they are dragged
    /// from.</summary>
    public DropOffer? OfferDrop(DropRequest request)
        => DropHitTesting.IsInside(this.ElementUnder(request.At), Terminal) ? new DropOffer(DropEffect.Copy) : null;

    public Task AcceptDropAsync(DropRequest request)
    {
        if (_model is { } model && model.FormatDroppedPaths(request.Payload) is { } text)
        {
            model.Type(text);
            Terminal.Focus();
        }
        return Task.CompletedTask;
    }
}
