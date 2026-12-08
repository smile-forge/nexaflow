using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexaflow.Features.Serial.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Serial.Views;

/// <summary>
/// Draws a <see cref="SerialViewModel"/>: the serial terminal's page. What it holds here is only what bindings cannot say —
/// the transcript following what arrives as a terminal does, unless the reader has scrolled back to look, and Up and Down in
/// the line to send stepping through what was sent before, with the caret left at the end of the line recalled.
/// <para>
/// Made once for its page and kept until the page closes, when the view-model — and the port it may hold open — is let go.
/// </para>
/// </summary>
[ViewFor(typeof(SerialViewModel))]
public partial class SerialView : UserControl, IDisposable
{
    private readonly SerialViewModel? _model;
    private ScrollViewer? _scroller;
    private bool _followQueued;

    public SerialView() => InitializeComponent();

    public SerialView(SerialViewModel model) : this()
    {
        _model = model;
        DataContext = model;
        model.Transcript.CollectionChanged += OnTranscriptChanged;
        TranscriptList.TemplateApplied += (_, e) => _scroller = e.NameScope.Find<ScrollViewer>("PART_ScrollViewer");
        SendBox.AddHandler(KeyDownEvent, OnSendBoxKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>
    /// A line arrived: if the reader was at the end before it did, the list is taken to the new end once it has been laid out
    /// — one move for however many lines a take-in brought.
    /// </summary>
    private void OnTranscriptChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Add || _followQueued || !AtEnd()) return;
        _followQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            _followQueued = false;
            if (_model is { Transcript.Count: > 0 } model) TranscriptList.ScrollIntoView(model.Transcript.Count - 1);
        }, DispatcherPriority.Background);
    }

    /// <summary>Whether the list stands at its end — as it was laid out, before what just arrived.</summary>
    private bool AtEnd() => _scroller is not { } s || s.Offset.Y + s.Viewport.Height >= s.Extent.Height - 2;

    private void OnSendBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (_model is null || e.KeyModifiers != KeyModifiers.None) return;
        var recall = e.Key switch
        {
            Key.Up => _model.RecallOlderCommand,
            Key.Down => _model.RecallNewerCommand,
            _ => null,
        };
        if (recall is null) return;
        recall.Execute(null);
        SendBox.CaretIndex = SendBox.Text?.Length ?? 0;
        e.Handled = true;
    }

    /// <summary>The page closed: the view-model closes the port and lets go of the link.</summary>
    public void Dispose()
    {
        if (_model is not null) _model.Transcript.CollectionChanged -= OnTranscriptChanged;
        _model?.Dispose();
        GC.SuppressFinalize(this);
    }
}
