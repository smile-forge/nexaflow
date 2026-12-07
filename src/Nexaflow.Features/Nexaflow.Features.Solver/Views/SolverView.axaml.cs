using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Nexaflow.Features.Solver.Model;
using Nexaflow.Features.Solver.Palette;
using Nexaflow.Features.Solver.ViewModels;
using Nexaflow.IO.Documents;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Features.Solver.Views;

/// <summary>
/// Draws a <see cref="SolverViewModel"/>: the Solver page. What it holds here is only what the controls cannot bind — where the
/// caret is when a palette key is pressed and which editor takes the keyboard when a tab is picked, the page's text copied and
/// pasted as IO.Documents writes and reads it, and Ctrl+Enter taking up the first chip ahead of the editor that would have taken
/// it as a new line.
/// <para>
/// Made once for its page and kept, moved between panes and windows, until the page closes — so nothing it listens to is let go of
/// when it leaves the screen, and the view-model is let go of when the shell lets go of this.
/// </para>
/// </summary>
[ViewFor(typeof(SolverViewModel))]
public partial class SolverView : UserControl, IDisposable
{
    private readonly SolverViewModel? _model;

    public SolverView() => InitializeComponent();

    public SolverView(SolverViewModel model) : this()
    {
        _model = model;

        // Copying and pasting in this page's text, as IO.Documents writes a copy and reads a paste.
        NexaTextSurface.AddCopyingHandler(this, (_, e) => e.Placed = ContentClipboard.PlaceAsync(ClipboardRouter.ClipboardFor(this), e.Copy));
        NexaTextSurface.AddPastingHandler(this, (_, e) => e.Pasted = ContentClipboard.ReadAsync(ClipboardRouter.ClipboardFor(this)));

        DataContext = model;

        model.InsertRequested += OnInsertRequested;
        model.DefinitionReplaced += OnDefinitionReplaced;
        model.PropertyChanged += OnModelPropertyChanged;

        // Ahead of the editors: the Calc field and the text surfaces would each take Enter as a new line.
        AddHandler(KeyDownEvent, OnKeyDownAhead, RoutingStrategies.Tunnel);
    }

    /// <summary>The editor the current tab shows, or null on Calc - which has a plain field instead.</summary>
    private NexaTextSurface? Editor => _model switch
    {
        { IsLatexMode: true } => LatexInput,
        { IsTextMode: true } => ProseInput,
        _ => null,
    };

    /// <summary>On screen: the caret goes to whichever editor the tab shows.</summary>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        FocusDefinition();
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Picking a tab means "I am going to type here", so the caret belongs in its editor - otherwise the rail keeps the keyboard
        // and the formula shows no caret until the first key finds its way in.
        if (e.PropertyName == nameof(SolverViewModel.Mode)) FocusDefinition();
    }

    /// <summary>
    /// Puts the caret in whichever editor the current tab shows. At background priority, after the layout that makes the editor
    /// visible and after whatever the shell does with focus while it puts a new tab up - sooner, the editor is still hidden, or the
    /// shell's own focusing overrules it.
    /// </summary>
    private void FocusDefinition() => Dispatcher.UIThread.Post(() =>
    {
        if (_model is { IsCalcMode: true }) CalcInput.Focus();
        else if (Editor is { IsEffectivelyVisible: true } editor) editor.Focus();
    }, DispatcherPriority.Background);

    /// <summary>Ctrl+Enter answers the definition with the first chip on offer, wherever the keyboard is on the page.</summary>
    private void OnKeyDownAhead(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.Control || _model is null) return;

        _model.RunFirstChipCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>
    /// Applies a palette key to whichever editor is showing. The keys never take the keyboard, so the caret is still where the
    /// reader left it, and the key goes there.
    /// </summary>
    private void OnInsertRequested(PaletteKey key)
    {
        if (key.Insert.Length == 0) return;

        if (_model is { IsCalcMode: true })
        {
            PressInCalc(key);
            return;
        }

        if (Editor is not { } editor) return;

        // Where the caret is, is the engine's to know: a symbol goes where the reader is looking - inside the exponent they were
        // editing - and only where they have not looked anywhere yet does it go into the first thing written.
        if (!editor.IsKeyboardFocusWithin) editor.FocusFirstBlock();

        // A wrapping key over a selection takes it as its argument; over nothing it writes the pair, and an argument left empty
        // becomes a hole when it is parsed. Nothing is written that the reader did not ask for.
        if (key.InsertKind == KeyInsert.Wrapping) editor.Wrap(key.Insert, key.Close);
        else editor.Insert(key.Insert, key.CaretBack);

        editor.Focus();
    }

    /// <summary>Presses <paramref name="key"/> in the Calc field, as <see cref="CalcKeyEdit"/> says it lands.</summary>
    private void PressInCalc(PaletteKey key)
    {
        var start = Math.Min(CalcInput.SelectionStart, CalcInput.SelectionEnd);
        var field = new CalcField(CalcInput.Text ?? string.Empty, start, Math.Abs(CalcInput.SelectionEnd - CalcInput.SelectionStart));
        if (CalcKeyEdit.Apply(field, key) is not { } pressed) return;

        CalcInput.Text = pressed.Text;
        CalcInput.SelectionStart = pressed.SelectionStart;
        CalcInput.SelectionEnd = pressed.SelectionStart + pressed.SelectionLength;
        CalcInput.Focus();
    }

    /// <summary>
    /// Parks the caret at the end after a wholesale replacement - clear, backspace, "use as definition", or the AI setting it. The
    /// Latex and Text editors show their documents, which the page loaded; only the Calc field is a string the caret is put back in.
    /// </summary>
    private void OnDefinitionReplaced(string text)
    {
        if (_model is { IsCalcMode: true }) CalcInput.CaretIndex = CalcInput.Text?.Length ?? 0;
    }

    /// <summary>The page closed: the view-model lets go of what it is working on, and keeps the recent strip for next time.</summary>
    public void Dispose()
    {
        if (_model is { } model)
        {
            model.InsertRequested -= OnInsertRequested;
            model.DefinitionReplaced -= OnDefinitionReplaced;
            model.PropertyChanged -= OnModelPropertyChanged;
            model.Dispose();
        }

        GC.SuppressFinalize(this);
    }
}
