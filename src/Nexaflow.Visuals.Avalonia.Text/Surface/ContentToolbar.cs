using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// A toolbar beside a <see cref="NexaTextSurface"/>: what the language written where the caret stands offers there — the same controls a
/// right-click opens (<see cref="ContentEngine.RibbonAtCaret"/>), each saying what the content says there now — drawn in one row and asked
/// again as the caret moves, what is picked out changes, the document changes or who may write in it does. It knows nothing of any language:
/// it shows what the surface's engine hands it, and is empty and hidden where that is nothing.
/// </summary>
public sealed class ContentToolbar : UserControl
{
    public static readonly StyledProperty<NexaTextSurface?> SurfaceProperty =
        AvaloniaProperty.Register<ContentToolbar, NexaTextSurface?>(nameof(Surface));

    private NexaTextSurface? _watched;
    private ContentEditor? _editor;
    private EditedDocument? _document;
    private bool _asking;
    private string? _shown;

    public ContentToolbar() => IsVisible = false;

    /// <summary>The surface whose caret the toolbar follows.</summary>
    public NexaTextSurface? Surface
    {
        get => GetValue(SurfaceProperty);
        set => SetValue(SurfaceProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SurfaceProperty) Watch(Surface);
    }

    /// <summary>Follows <paramref name="surface"/>: its caret, what is picked out, its document and who may write in it.</summary>
    private void Watch(NexaTextSurface? surface)
    {
        if (_watched is not null) _watched.PropertyChanged -= SurfaceChanged;
        _watched = surface;
        if (_watched is not null) _watched.PropertyChanged += SurfaceChanged;

        Rewire();
        Later();
    }

    private void SurfaceChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
    {
        // Naming the language is what gives the surface its editor and document, so it rewires the toolbar as a new editor does.
        var rewired = change.Property == NexaTextSurface.EditorProperty || change.Property == NexaTextSurface.DocumentProperty
                      || change.Property == NexaTextSurface.WrittenInProperty;
        if (rewired) Rewire();
        if (rewired || change.Property == NexaTextSurface.IsReadOnlyProperty) Later();
    }

    /// <summary>Follows the surface's editor and document as they now are.</summary>
    private void Rewire()
    {
        if (_editor is not null)
        {
            _editor.CaretMoved -= Moved;
            _editor.SelectionChanged -= Moved;
        }

        if (_document is not null) _document.Changed -= Written;

        var shown = _watched is { HasEngine: true } surface ? surface : null;
        _editor = shown?.Editor;
        _document = shown?.Document;

        if (_editor is not null)
        {
            _editor.CaretMoved += Moved;
            _editor.SelectionChanged += Moved;
        }

        if (_document is not null) _document.Changed += Written;
    }

    private void Moved(object? sender, EventArgs args) => Later();

    private void Written(object? sender, ContentSourceChange change) => Later();

    /// <summary>
    /// Asks again once what moved has been laid: a run of moves — a key held, a drag — asks once, after them, at the priority the surface lays
    /// at, so the caret's piece is the one the content now stands as.
    /// </summary>
    private void Later()
    {
        if (_asking) return;

        _asking = true;
        Dispatcher.UIThread.Post(Asked, DispatcherPriority.Background);
    }

    private void Asked()
    {
        _asking = false;

        var ribbon = _watched?.CaretRibbon();
        var shown = ribbon is null ? null : Said(ribbon.Controls);
        if (shown == _shown) return;

        _shown = shown;
        IsVisible = ribbon is not null;
        Content = ribbon is null ? null : new DiagramRibbon(ribbon.Controls, made =>
        {
            ribbon.Use(made);

            // The reader goes on writing where they were.
            _watched?.Focus();
        }, docked: true);
    }

    /// <summary>What the controls say, in a word for each: rebuilt only where something on the toolbar would show otherwise.</summary>
    private static string Said(IReadOnlyList<MiniRibbonControl> controls) => string.Join('|', controls.Select(control => control switch
    {
        MiniRibbonChoice choice => $"{choice.Id}={choice.Current}:{choice.Options.Count}",
        MiniRibbonEntry entry => $"{entry.Id}={entry.Current}:{entry.Listed.Count}",
        MiniRibbonButton button => $"{button.Id}:{button.Disabled}",
        _ => control.Id,
    }));
}
