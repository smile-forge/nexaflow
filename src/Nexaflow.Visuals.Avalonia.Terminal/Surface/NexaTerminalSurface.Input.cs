using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;
using Avalonia.Media;
using Nexaflow.Interaction;
using KeyModifiers = Avalonia.Input.KeyModifiers;
using Nexaflow.Localization;
using Nexaflow.Terminal;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

namespace Nexaflow.Visuals.Avalonia.Terminal;

// ── What the person does in the surface ──────────────────────────────────────
//
// Keys that are characters arrive as text — so the layout and the IME are honoured — and go to the shell as typed; keys that are not are
// sent as a terminal sends them. Some keys are the surface's own and never reach the shell: copying and pasting (Ctrl+C copies only
// when something is picked out — with nothing picked out it is the interrupt it always is), picking everything out, and scrolling back.
public sealed partial class NexaTerminalSurface : IPasteTarget
{
    // Lines a notch of the wheel moves the view.
    private const int WheelLines = 3;

    private TerminalSelection? _selection;
    private bool _picking;
    private TerminalImeClient? _ime;
    private NexaTerminalSurfaceAutomationPeer? _peer;

    // What the IME is composing, drawn at the cursor until it is committed as text.
    private string? _composition;

    /// <summary>What is picked out, as text: the selection's words, line by line; empty when nothing is.</summary>
    public string SelectedText
        => _shown is { } display && _selection is { } selection && !selection.IsEmpty(display)
            ? display.TextBetween(selection.Span(display).Start, selection.Span(display).End)
            : string.Empty;

    /// <summary>Whether anything is picked out.</summary>
    public bool HasSelection => SelectedText.Length > 0;

    private void AddInputHandlers()
    {
        AddHandler(TextInputMethodClientRequestedEvent, (_, e) =>
        {
            e.Client = _ime ??= new TerminalImeClient(this);
            e.Handled = true;
        });
    }

    internal void Attach(NexaTerminalSurfaceAutomationPeer peer) => _peer = peer;

    // ── Keys ──────────────────────────────────────────────────────────────

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || _shown is not { } display) return;
        e.Handled = Handled(e.Key, e.KeyModifiers, e.KeySymbol, display);
    }

    /// <summary>What a key does here; whether it was the surface's to take.</summary>
    internal bool Handled(Key key, KeyModifiers modifiers, string? symbol, TerminalDisplay display)
    {
        bool ctrl  = modifiers.HasFlag(KeyModifiers.Control);
        bool shift = modifiers.HasFlag(KeyModifiers.Shift);
        bool alt   = modifiers.HasFlag(KeyModifiers.Alt);

        // Copy: Ctrl+Shift+C always; Ctrl+C and Ctrl+Insert only with something picked out.
        if ((ctrl && shift && !alt && key == Key.C) || (ctrl && !shift && !alt && key is Key.C or Key.Insert && HasSelection))
        {
            Copy();
            return true;
        }

        // Paste: Ctrl+V, Ctrl+Shift+V and Shift+Insert, through the window's clipboard to this surface.
        if ((ctrl && !alt && key == Key.V) || (shift && !ctrl && !alt && key == Key.Insert))
        {
            ClipboardRouter.Paste(this);
            return true;
        }

        if (ctrl && shift && !alt)
        {
            switch (key)
            {
                case Key.A:    SelectAll(); return true;
                case Key.Up:   ScrollBy(-1); return true;
                case Key.Down: ScrollBy(1); return true;
                case Key.Home: ScrollTo(0); return true;
                case Key.End:  FollowOutput(); return true;
            }
        }

        if (shift && !ctrl && !alt && key is Key.PageUp or Key.PageDown)
        {
            ScrollBy(key == Key.PageUp ? -Math.Max(1, _rows - 1) : Math.Max(1, _rows - 1));
            return true;
        }

        if (Input is not { } input) return false;

        // Ctrl+Break: the program that would not stop is ended, the shell kept. Windows names Break Cancel.
        if (ctrl && key is Key.Cancel or Key.Pause)
        {
            input.TerminateForeground();
            Typed();
            return true;
        }

        if (key == Key.Enter && !alt)
        {
            input.Enter();
            Typed();
            return true;
        }

        if (TerminalKeySequences.Encode(key, modifiers, display.Modes, symbol) is not { } sequence) return false;
        input.Press(sequence);
        Typed();
        return true;
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || Input is not { } input || string.IsNullOrEmpty(e.Text)) return;

        // A control character arrives as its key, already sent; one repeated here would be sent twice.
        if (e.Text.All(char.IsControl)) return;
        _composition = null;
        input.Type(e.Text);
        Typed();
        e.Handled = true;
    }

    /// <summary>Something went to the shell: the view goes back to the output, the cursor shows, and what was picked out is let go.</summary>
    private void Typed()
    {
        _selection = null;
        FollowOutput();
        Caret(restart: true);
    }

    // ── The clipboard ─────────────────────────────────────────────────────

    private static readonly string[] Pasted = [DragKinds.Text];

    public IReadOnlyList<string> PasteKinds => Pasted;

    /// <summary>Text pasted goes to the shell as typed — between the program's paste brackets when it asked for them, so no line of it runs
    /// on its own.</summary>
    public Task PasteAsync(IDragPayload pasted)
    {
        if (pasted.Text() is { Length: > 0 } text && Input is { } input)
        {
            input.Type(TerminalKeySequences.Paste(text, _shown?.Modes ?? TerminalModes.None));
            Typed();
        }
        return Task.CompletedTask;
    }

    /// <summary>Copies what is picked out — or, with nothing picked out, everything shown — and lets go of the selection.</summary>
    public void Copy()
    {
        if (_shown is not { } display) return;
        var text = HasSelection ? SelectedText : display.Text();
        _selection = null;
        InvalidateVisual();
        if (text.Length > 0) _ = ClipboardRouter.Write(this, ComposedPayload.OfText(text));
    }

    /// <summary>Picks out every line shown.</summary>
    public void SelectAll()
    {
        if (_shown is not { } display || display.LineCount == 0) return;
        _selection = new TerminalSelection(new TerminalPoint(display.FirstLineNumber, 0),
                                           new TerminalPoint(display.FirstLineNumber + display.LineCount - 1, int.MaxValue),
                                           TerminalSelectionUnit.Character);
        InvalidateVisual();
    }

    /// <summary>Lets go of the scrollback; the screen stays.</summary>
    public void ClearScrollback()
    {
        _selection = null;
        _shown?.ClearScrollback();
        FollowOutput();
    }

    private ContextMenu BuildMenu()
    {
        var copy = Item("Terminal_Copy", "Terminal.Console.Copy", Copy);
        var paste = Item("Terminal_Paste", "Terminal.Console.Paste", () => ClipboardRouter.Paste(this));
        var selectAll = Item("Terminal_SelectAll", "Terminal.Surface.SelectAll", SelectAll);
        var clear = Item("Terminal_ClearScrollback", "Terminal.Surface.ClearScrollback", ClearScrollback);
        copy.InputGesture  = new KeyGesture(Key.C, KeyModifiers.Control | KeyModifiers.Shift);
        paste.InputGesture = new KeyGesture(Key.V, KeyModifiers.Control);
        selectAll.InputGesture = new KeyGesture(Key.A, KeyModifiers.Control | KeyModifiers.Shift);

        var menu = new ContextMenu { ItemsSource = new Control[] { copy, paste, new Separator(), selectAll, clear } };
        menu.Opening += (_, _) => paste.IsEnabled = ClipboardRouter.CanPaste(this);
        return menu;

        static MenuItem Item(string id, string words, Action act)
        {
            var item = new MenuItem { Header = Str.Get(words) };
            AutomationProperties.SetAutomationId(item, id);
            item.Click += (_, _) => act();
            return item;
        }
    }

    // ── The pointer ───────────────────────────────────────────────────────

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus(NavigationMethod.Pointer);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || _shown is not { } display || PlaceAt(point.Position) is not { } at) return;

        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _selection is { } held)
            _selection = held with { Active = at };
        else
        {
            var unit = e.ClickCount switch
            {
                2 => TerminalSelectionUnit.Word,
                >= 3 => TerminalSelectionUnit.Line,
                _ => TerminalSelectionUnit.Character,
            };
            _selection = new TerminalSelection(at, at, unit);
        }

        _picking = true;
        e.Pointer.Capture(this);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_picking || _selection is not { } selection) return;

        var position = e.GetPosition(this);
        // Dragged past the top or the bottom, the view scrolls to show more of what is being picked out.
        if (position.Y < _area.Top) ScrollBy(-1);
        else if (position.Y > _area.Bottom) ScrollBy(1);

        if (PlaceAt(position) is { } at && at != selection.Active)
        {
            _selection = selection with { Active = at };
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_picking) return;
        _picking = false;
        e.Pointer.Capture(null);
        if (_shown is { } display && _selection is { } selection && selection.IsEmpty(display)) _selection = null;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        // Ctrl with the wheel is the page's zoom.
        if (e.Handled || e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Delta.Y == 0 || _shown is not { } display) return;

        int notches = (int)Math.Round(e.Delta.Y * WheelLines);
        if (notches == 0) notches = Math.Sign(e.Delta.Y);

        // A full-screen program has no scrollback to show: the wheel moves it, as its arrow keys do.
        if (display.IsAltScreen && Input is { } input)
        {
            var arrow = TerminalKeySequences.Encode(notches > 0 ? Key.Up : Key.Down, KeyModifiers.None, display.Modes)!;
            for (int at = 0; at < Math.Abs(notches); at++) input.Press(arrow);
        }
        else ScrollBy(-notches);
        e.Handled = true;
    }

    /// <summary>The place between cells nearest <paramref name="position"/>: the line under it and the column boundary closest to it.</summary>
    private TerminalPoint? PlaceAt(Point position)
    {
        if (_shown is not { } display || Shaper is not { } shaper || display.LineCount == 0) return null;
        int row    = (int)Math.Floor((position.Y - _area.Top) / shaper.LineHeight);
        int index  = Math.Clamp(TopIndex(display) + row, 0, display.LineCount - 1);
        int column = Math.Max(0, (int)Math.Round((position.X - _area.Left) / shaper.CellWidth));
        return new TerminalPoint(display.FirstLineNumber + index, column);
    }

    // ── What the IME composes ─────────────────────────────────────────────

    /// <summary>Where the cursor stands in the surface's space — where the IME shows what it composes.</summary>
    internal Rect CursorBox
    {
        get
        {
            if (_shown is not { } display || Shaper is not { } shaper) return default;
            return CellBox(display.CursorLine - TopIndex(display), display.CursorColumn, shaper);
        }
    }

    internal void Compose(string? text)
    {
        _composition = string.IsNullOrEmpty(text) ? null : text;
        InvalidateVisual();
    }

    /// <summary>What the IME is composing, underlined on a page-coloured box at the cursor, until it is committed.</summary>
    private void DrawComposition(DrawingContext context, TerminalDisplay display, int top, TerminalShaper shaper, TerminalInks inks)
    {
        if (_composition is not { Length: > 0 } composing) return;
        int row = display.CursorLine - top;
        if (row < 0 || row >= _rows) return;

        var line   = TerminalLine.Of(composing, new TerminalStyle(TerminalColor.Default, TerminalColor.Default, TerminalAttributes.Underline));
        var shaped = shaper.Shape(line, inks);
        var box    = CellBox(row, display.CursorColumn, shaper);
        using (context.PushTransform(Matrix.CreateTranslation(box.X, box.Y)))
        {
            context.FillRectangle(inks.Page, new Rect(0, 0, line.Text.Length * shaper.CellWidth, shaper.LineHeight));
            foreach (var (run, brush) in shaped.Glyphs) context.DrawGlyphRun(brush, run);
            foreach (var (from, to, brush) in shaped.Strokes) context.DrawLine(new Pen(brush, shaper.StrokeWidth), from, to);
        }
        shaped.Dispose();
    }

    /// <summary>The surface as the IME sees it: a place to compose at — the cursor — with no text around it to reconvert.</summary>
    private sealed class TerminalImeClient(NexaTerminalSurface surface) : TextInputMethodClient
    {
        public override Visual TextViewVisual => surface;

        public override bool SupportsPreedit => true;

        public override bool SupportsSurroundingText => false;

        public override string SurroundingText => string.Empty;

        public override Rect CursorRectangle => surface.CursorBox;

        public override TextSelection Selection { get; set; }

        public override void SetPreeditText(string? preeditText) => surface.Compose(preeditText);

        /// <summary>The cursor moved: the IME's window follows it.</summary>
        public void Moved() => RaiseCursorRectangleChanged();
    }
}
