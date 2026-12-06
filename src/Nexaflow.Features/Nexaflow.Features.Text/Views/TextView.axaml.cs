using System.ComponentModel;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;


using Nexaflow.Features.Text.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Text.Views;

/// <summary>
/// Draws a <see cref="TextViewModel"/>: the Text page. Thin: the surface draws the view-model's document through the view-model's editor.
/// What it holds here is only what the controls cannot bind — the surface's own undo, redo and clipboard behind the toolbar's buttons, the
/// copy and paste written as IO.Documents writes and reads them, the keyboard put where the find bar or the go-to-line box opens and back
/// on the text when it closes, and Ctrl+wheel zooming the page rather than scrolling it.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes: the file is read the first time it is shown,
/// and the view-model let go of when the shell lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(TextViewModel))]
public partial class TextView : UserControl, IDisposable
{
    private TextViewModel? _model;

    public TextView()
    {
        InitializeComponent();

        // Copying and pasting in this page's text, as IO.Documents writes a copy and reads a paste.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        NexaTextSurface.AddPastingHandler(this, (_, e) => e.Pasted = ContentClipboard.ReadAsync(ClipboardRouter.ClipboardFor(this)));

        Surface.AddHandler(PointerWheelChangedEvent, OnSurfaceWheel, RoutingStrategies.Tunnel);
        Loaded += (_, _) => _ = _model?.EnsureLoadedAsync();
    }

    public TextView(TextViewModel model) : this() => DataContext = model;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
            _model.FindBarFocusRequested -= FocusFindBox;
            _model.GoToLineRequested -= OpenGoToLine;
        }

        _model = DataContext as TextViewModel;
        if (_model is null) return;

        _model.PropertyChanged += OnModelChanged;
        _model.FindBarFocusRequested += FocusFindBox;
        _model.GoToLineRequested += OpenGoToLine;
        if (IsLoaded) _ = _model.EnsureLoadedAsync();
    }

    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The bar closed with the keyboard in it (Esc, or its ✕): the keyboard goes back to the text it was searching.
        if (e.PropertyName == nameof(TextViewModel.IsFindBarOpen) && _model?.IsFindBarOpen == false && FindBar.IsKeyboardFocusWithin)
            Surface.Focus();
    }

    /// <summary>The find bar opened: the keyboard in its box, what is in it picked out to be typed over. The bar is shown by then — its
    /// visibility follows the view-model as it changes — so the box can take the keyboard at once.</summary>
    private void FocusFindBox()
    {
        FindBox.Focus();
        FindBox.SelectAll();
    }

    private void OpenGoToLine() => FlyoutBase.ShowAttachedFlyout(GoToLineButton);

    /// <summary>The go-to-line box dropped down: the keyboard in it, its content attached by the time the flyout says it is open.</summary>
    private void GoToLineFlyout_Opened(object? sender, EventArgs e) => GoToLineBox.Focus();

    /// <summary>Enter in the go-to-line box goes there and closes it; a number that names no line leaves it open.</summary>
    private void GoToLineBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;

        e.Handled = true;
        GoToAskedLine();
    }

    /// <summary>
    /// Its Go button goes there and closes it. Gone to here rather than through the button's own command: closing the box takes the button
    /// out of the page, and a command bound through it would be gone by the time the button came to run it.
    /// </summary>
    private void GoToLine_Click(object? sender, RoutedEventArgs e) => GoToAskedLine();

    /// <summary>Goes to the line the box names, then closes the box and gives the keyboard back to the text; nothing, where it names none.</summary>
    private void GoToAskedLine()
    {
        if (_model is null || !_model.GoToLineCommand.CanExecute(null)) return;

        _model.GoToLineCommand.Execute(null);
        CloseGoToLine();
    }

    private void CloseGoToLine()
    {
        FlyoutBase.GetAttachedFlyout(GoToLineButton)?.Hide();
        Surface.Focus();
    }

    /// <summary>Ctrl+wheel zooms the page rather than scrolling it.</summary>
    private void OnSurfaceWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_model is not null) e.Handled = _model.Zoom.TryWheel(e);
    }

    private void Undo_Click(object? sender, RoutedEventArgs e) => Surface.Undo();

    private void Redo_Click(object? sender, RoutedEventArgs e) => Surface.Redo();

    private void Cut_Click(object? sender, RoutedEventArgs e) => Surface.Cut();

    private void Copy_Click(object? sender, RoutedEventArgs e) => Surface.CopySelection();

    private void Paste_Click(object? sender, RoutedEventArgs e) => Surface.Paste();

    /// <summary>The page closed: the view-model lets go of the file, its watch and its search.</summary>
    public void Dispose()
    {
        if (_model is null) return;

        _model.PropertyChanged -= OnModelChanged;
        _model.FindBarFocusRequested -= FocusFindBox;
        _model.GoToLineRequested -= OpenGoToLine;
        _model.Dispose();
        _model = null;
    }
}
