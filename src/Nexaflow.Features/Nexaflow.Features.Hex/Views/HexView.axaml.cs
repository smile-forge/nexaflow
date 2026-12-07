using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Hex.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Hex.Views;

/// <summary>
/// Draws a <see cref="HexViewModel"/>: the hex editor. Everything else is bound; what is here is what only the controls can say — Ctrl+wheel
/// zooming wherever the pointer is over the page, Ctrl+G putting the keyboard in the Go To box, the bytes taking the keyboard when the page
/// opens or another feature re-points it, and how wide the decoded pane was dragged, so hiding and showing it keeps that.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes; the view-model is let go of when the shell
/// lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(HexViewModel))]
public partial class HexView : UserControl, IDisposable
{
    /// <summary>Narrowest the decoded pane may be dragged while it shows.</summary>
    private const double EvalPaneMinWidth = 80;

    private HexViewModel? _model;

    /// <summary>Width the decoded pane had when it was last shown — so hiding and showing it does not undo a drag.</summary>
    private double _evalPaneWidth = 200;

    /// <summary>The decoded pane's column: the third, after the hex grid and the splitter.</summary>
    private ColumnDefinition EvalColumn => ContentGrid.ColumnDefinitions[2];

    public HexView() => InitializeComponent();

    internal HexView(HexViewModel model) : this()
    {
        _model      = model;
        DataContext = model;

        model.PropertyChanged += OnModelPropertyChanged;
        model.RangeRevealed   += OnRangeRevealed;

        // Ctrl+wheel zooms wherever it is over the page; a plain wheel goes on to the panes, which scroll by rows.
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.G, KeyModifiers.Control), Command = new RelayCommand(FocusGoto) });

        SyncEvalPane();
    }

    /// <summary>The page closed: the view-model lets go of the file.</summary>
    public void Dispose()
    {
        if (_model is null) return;

        RemoveHandler(PointerWheelChangedEvent, OnWheel);
        _model.PropertyChanged -= OnModelPropertyChanged;
        _model.RangeRevealed   -= OnRangeRevealed;
        _model.Dispose();
        _model = null;
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// The page is on screen: the bytes take the keyboard, and once the file has opened — or failed to — a read failure is reported, now
    /// that there is a window for the prompt to land in. Runs again each time the page is shown after a move; neither repeats anything.
    /// </summary>
    protected override async void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (_model is not { } model) return;

        HexPanel.Focus();
        await model.Loaded;
        if (_model is null) return;
        model.CheckReadable();
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_model is { } model && model.Zoom.TryWheel(e)) e.Handled = true;
    }

    private void FocusGoto()
    {
        GotoBox.Focus();
        GotoBox.SelectAll();
    }

    private void OnRangeRevealed() => HexPanel.Focus();

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(HexViewModel.ShowEvaluatePane)) SyncEvalPane();
    }

    /// <summary>
    /// Opens or closes the decoded pane's column. The splitter sets the column's width as it is dragged, so the width is the column's and
    /// not a binding's; closing remembers it, and opening gives it back.
    /// </summary>
    private void SyncEvalPane()
    {
        if (_model is null) return;

        if (_model.ShowEvaluatePane)
        {
            EvalColumn.MinWidth = EvalPaneMinWidth;
            EvalColumn.Width    = new GridLength(_evalPaneWidth);
        }
        else
        {
            if (EvalColumn.ActualWidth >= EvalPaneMinWidth) _evalPaneWidth = EvalColumn.ActualWidth;
            EvalColumn.MinWidth = 0;
            EvalColumn.Width    = new GridLength(0);
        }
    }
}
