using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

using Avalonia.Threading;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Binding;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// Content shown by an engine of the test's own, as the text control shows it — the same look, the same say in whether it is written in,
/// the same host — with nothing drawing it: for a test of what the engine does, the reader's hand on it said in the content's own units.
/// <para>
/// It follows up what it finds out on the test's own thread, as the control does, so a pump of the dispatcher lets a slower reading land.
/// What the control does with the pixels of a screen is the control's, and its tests drive a control; everything a key, a press or a drag
/// comes to, and every fact only the engine holds — where the caret is shown, what a carry would make, what the pointer shows — is asked
/// here, of the engine, through what any host hands it (<see cref="ContentEngine.Input"/>).
/// </para>
/// </summary>
internal sealed class ShownEngine
{
    /// <summary>
    /// <paramref name="source"/> shown in <paramref name="language"/> — a markdown document unless that names another — drawn in <paramref name="style"/>,
    /// answered by <paramref name="host"/>, reading what is bound in it from <paramref name="data"/>, and laid in <paramref name="room"/>.
    /// </summary>
    public ShownEngine(string source, string language = ContentLanguages.MarkdownLanguage, LayoutStyle? style = null, ILayoutActions? host = null, bool readOnly = false,
                       double room = 600, IDataContext? data = null, Size? view = null, bool wraps = false)
        : this(new EditedDocument(source), language, style, host, readOnly, room, data, view, wraps)
    {
    }

    /// <summary>
    /// <paramref name="document"/> shown the same way — with a view of its own <paramref name="view"/> large where that is said, as content that
    /// scrolls itself has, and its lines wrapped where <paramref name="wraps"/> says.
    /// </summary>
    public ShownEngine(EditedDocument document, string language = ContentLanguages.MarkdownLanguage, LayoutStyle? style = null, ILayoutActions? host = null, bool readOnly = false,
                       double room = 600, IDataContext? data = null, Size? view = null, bool wraps = false)
    {
        Engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, language, ThreadTurns.ForThisThread()) { PaperStyle = AvaloniaStyles.Light };
        Engine.Show(new ShownAs(style ?? AvaloniaStyles.Dark)
        {
            IsReadOnly = readOnly,
            WrapsLines = wraps,
            Actions = host,
            Inputs = new ContentInputs(Data: data),
        });
    Engine.Events = _heard;
        _heard.Shown = Engine;

        if (view is { } seen)
        {
            Engine.View.Scrolls = true;
            Engine.View.Sized(seen.Width, seen.Height);
        }

        Engine.EditedDocument = document;
        Engine.View.Fit(Engine.View.RoomOffered(room, unlimited: false));
    }

    /// <summary>A markdown document, answered by <paramref name="host"/>, laid in <paramref name="room"/>.</summary>
    public static ShownEngine Page(string markdown, ILayoutActions? host = null, bool readOnly = false, double room = 600) =>
        new(markdown, host: host, readOnly: readOnly, room: room);

    /// <summary>The engine.</summary>
    public ContentEngine Engine { get; }

    private readonly Heard _heard = new();

    /// <summary>Every address the content handed on to be followed, in order — what a host is asked to open.</summary>
    public IReadOnlyList<string> Navigated => _heard.Navigated;

    /// <summary>Every change in what is picked out, in order, as a page beside the content hears it.</summary>
    public IReadOnlyList<ContentSelectionChange> Selected => _heard.Selected;

    /// <summary>A change in what is picked out, said as it happens, as a page beside the content hears it.</summary>
    public event System.Action<ContentSelectionChange>? SelectionSaid
    {
        add => _heard.Said += value;
        remove => _heard.Said -= value;
    }

    /// <summary>Two presses on something, said with what they picked out, as a page beside the content hears it.</summary>
    public event System.Action<ContentSelectionChange>? DoubleClickSaid
    {
        add => _heard.Twice += value;
        remove => _heard.Twice -= value;
    }

    /// <summary>Every copy the content handed on for the clipboard, in order.</summary>
    public IReadOnlyList<ContentCopy> Copied => _heard.Copied;

    /// <summary>
    /// Waits, pumping the test's dispatcher, until a slower reading of what is shown has landed and been laid — what a reader has in front of
    /// them by the time they act — or <paramref name="patience"/> runs out. Whether it landed.
    /// </summary>
    public bool Reread(System.TimeSpan patience)
    {
        var until = System.DateTime.UtcNow + patience;
        while (Engine.Rereading && System.DateTime.UtcNow < until) MarkdownEditorHarness.Pump();

        return !Engine.Rereading;
    }

    /// <summary>What the engine asks of whatever shows it, heard and written down: an address is taken, and nothing else is answered.</summary>
    private sealed class Heard : IContentEvents
    {
        public List<string> Navigated { get; } = [];

        public List<ContentSelectionChange> Selected { get; } = [];

        public List<ContentCopy> Copied { get; } = [];

        /// <summary>The engine whose editor a paste is written through, as the surface writes what its window's clipboard holds — asked at the paste, since a new document brings a new editor.</summary>
        public ContentEngine? Shown { get; set; }

        public Task<bool>? OnCopy(ContentCopy copy)
        {
            Copied.Add(copy);
            MarkdownEditorHarness.Clipboard = ContentClipboard.Payload(copy);
            return Task.FromResult(true);
        }

        /// <summary>Heard and left to the host, as a page with nothing of its own to do with a link leaves it.</summary>
        public bool OnNavigate(string url)
        {
            Navigated.Add(url);
            return false;
        }

        public bool OnDoubleClick(ContentSelectionChange change)
        {
            Twice?.Invoke(change);
            return false;
        }

        public event System.Action<ContentSelectionChange>? Twice;

        /// <summary>What the surface does with its window's clipboard, done with the test's — which answers at once, so it is read here and now.</summary>
        public bool OnPaste()
        {
            if (Shown?.Editor is not { } editor || MarkdownEditorHarness.Clipboard is not { } pasted) return false;

            var (words, markdown) = ContentClipboard.Read(pasted);
            if (string.IsNullOrEmpty(words) && string.IsNullOrEmpty(markdown)) return false;

            editor.WritePasted(words ?? string.Empty, markdown ?? string.Empty);
            return true;
        }

        public LayoutPicture? OnPicture(ContentPart block) => null;

        public bool OnBlockSave(ContentPart block) => false;

        public bool OnPage(bool up) => false;

        public bool OnBeforeChange(EditState from, ContentChange change) => true;

        public void OnSelect(ContentSelectionChange change)
        {
            Selected.Add(change);
            Said?.Invoke(change);
        }

        public event System.Action<ContentSelectionChange>? Said;
    }

    /// <summary>The language the content is written in — <see cref="ContentLanguages.MarkdownLanguage"/> for a document.</summary>
    public string WrittenIn => Engine.WrittenIn;

    /// <summary>Whether nobody may write in it — said again, the engine shows it so.</summary>
    public bool IsReadOnly
    {
        get => Engine.IsReadOnly;
        set => Engine.Show(Engine.ShownAs! with { IsReadOnly = value });
    }

    /// <summary>Whether the whole of it is shown as the characters written — said again, the engine shows it so.</summary>
    public bool EditAsSource
    {
        get => Engine.ShownAs!.AsWritten;
        set => Engine.Show(Engine.ShownAs! with { AsWritten = value });
    }

    /// <summary>What is laid out. Always something: a builder always makes a layout.</summary>
    public Laid Laid => Engine.Frame.Laid;

    /// <summary>The document shown.</summary>
    public EditedDocument Document => Engine.EditedDocument;

    /// <summary>The document as it is being written: its source, the caret, what is picked out, and what is shown as typed.</summary>
    public EditState Current => Engine.Editor.State;

    /// <summary>The text shown, as it stands.</summary>
    public string Markdown => Engine.WrittenSource.ToString();

    /// <summary>Where the caret sits.</summary>
    public int Caret => Current.Caret;

    /// <summary>The start of the selected stretch.</summary>
    public int SelectionStart => Current.SelectionStart;

    /// <summary>How much is selected; nought when nothing is.</summary>
    public int SelectionLength => Current.SelectionLength;

    /// <summary>The selected text, or empty.</summary>
    public string SelectedText => Engine.WrittenPicked();

    /// <summary>Every stretch picked out.</summary>
    public IReadOnlyList<(int Start, int Length)> Selection => [.. Current.Selection.Select(range => (range.Start, range.Length))];

    /// <summary>The stretch shown as the characters written rather than set, or null when all of it is read.</summary>
    public (int Start, int Length)? ShownAsWritten => Current.Raw is { Length: > 0 } zone ? (zone.Start, zone.Length) : null;

    /// <summary>Whether the content holds the caret.</summary>
    public bool HasCaret => Engine.HasCaret;

    /// <summary>Whether the caret is drawn.</summary>
    public bool ShowsCaret => Engine.Frame.ShowsCaret;

    /// <summary>Whether the caret belongs in this content at all.</summary>
    public bool AcceptsCaret => Engine.AcceptsCaret;

    /// <summary>Where what is being carried would go into is outlined, where its language outlines that.</summary>
    public LayoutRect? Marking => Engine.Frame.Marking;

    /// <summary>Whether what is being carried is shown as the content would read once let go.</summary>
    public bool ShowsCarriedResult => Engine.Frame.Preview is not null;

    /// <summary>Puts the document back as <paramref name="state"/> had it, telling nobody it was written in.</summary>
    public void Restore(EditState state) => Engine.Editor.Restore(state);

    /// <summary>Gives the content the caret at <paramref name="offset"/> — at one place there, or the innermost where <paramref name="at"/> is none.</summary>
    public void TakeCaret(int offset, CaretPlace? at = null) => Engine.TakeCaret(offset, at);

    /// <summary>Moves the caret one stop. False when it ran off an end.</summary>
    public bool MoveCaret(bool forward, bool extend = false) => Engine.MoveCaret(forward, extend);

    /// <summary>Moves the caret up or down.</summary>
    public bool MoveCaretVertically(bool up, bool extend = false) => Engine.MoveCaretVertically(up, extend);

    /// <summary>Puts the caret at <paramref name="offset"/>, or stretches what is picked out to it.</summary>
    public void MoveCaretTo(int offset, bool extend = false) => Engine.Editor.MoveCaretTo(offset, extend);

    /// <summary>Selects a stretch, snapped out to whole constructs.</summary>
    public void Select(int start, int length) => Engine.Select(start, length);

    /// <summary>Picks nothing out.</summary>
    public void ClearSelection() => Engine.ClearSelection();

    /// <summary>Selects the next place still waiting to be written in. False when there is none.</summary>
    public bool SelectNextPlaceholder(bool forward = true) => Engine.SelectNextPlaceholder(forward);

    /// <summary>Brings a stretch into view and picks it out, and says whether the document had it to show.</summary>
    public bool Show((int Start, int Length) what, bool choose = true) => Engine.Places.Go(what, choose);

    /// <summary>Types one character at the caret, as the content makes of it.</summary>
    public void Type(char character) => Engine.Input(new ContentText(character.ToString()));

    /// <summary><paramref name="words"/> pasted at the caret as the language there writes them — and whether it said anything.</summary>
    public bool Paste(string words) => Engine.Pasted(words);

    /// <summary>Backspace. False where there was nothing to delete.</summary>
    public bool Backspace() => Engine.Backspace();

    /// <summary>Forward delete. False when the caret is already at the end.</summary>
    public bool Delete() => Engine.Delete();

    /// <summary>Ends whatever is half-written — what Space and Enter mean.</summary>
    public void Settle(string separator) => Engine.Settle(separator);

    /// <summary>A key, with the modifiers held — as the engine takes it.</summary>
    public bool Press(EditingKey key, HeldKeys held = HeldKeys.None) => Engine.Input(new ContentKey(key, held));

    /// <summary>A press at <paramref name="at"/> on the page, held with <paramref name="modifiers"/>. True where the content took it.</summary>
    public bool BeginPointerSelect(Point at, KeyModifiers modifiers = KeyModifiers.None) => Engine.Input(new ContentPress(at.ToLayout(), 1, Held(modifiers)));

    /// <summary>The pointer moved to <paramref name="at"/> while pressed.</summary>
    public void ExtendPointerSelect(Point at) => Engine.Input(new ContentDrag(at.ToLayout()));

    /// <summary>The press was let go.</summary>
    public void EndPointerSelect() => Engine.Input(new ContentRelease());

    /// <summary>Two presses at <paramref name="at"/>.</summary>
    public bool PointerDoubleClick(Point at) => Engine.Input(new ContentPress(at.ToLayout(), 2));

    /// <summary>The wheel turned sideways <paramref name="by"/> along over <paramref name="at"/>. False where nothing there slides.</summary>
    public bool PointerSlid(Point at, double by) => Engine.Input(new ContentSlide(at.ToLayout(), by));

    /// <summary>The pointer at <paramref name="at"/> on the page: what it shows there.</summary>
    public PointerShape PointerAt(Point at)
    {
        Engine.Input(new ContentHover(at.ToLayout()));
        return Engine.Pointer.Shape;
    }

    /// <summary>What the piece under the pointer says while it rests there; null where it says nothing.</summary>
    public string? Saying => Engine.Pointer.Tip;

    /// <summary>The ribbon a right-click at <paramref name="at"/> on the page opens, or null where there is nothing to offer there.</summary>
    public ContentRibbon? Ribbon(Point at) => Engine.RibbonAt(at.ToLayout());

    /// <summary>The ribbon a right-click at <paramref name="at"/> opens, drawn as the control draws it — or null where nothing is offered there.</summary>
    public Control? BuildRibbon(Point at) => Ribbon(at) is { } ribbon ? new DiagramRibbon(ribbon.Controls, ribbon.Use) : null;

    /// <summary>A right-click at <paramref name="at"/>: what it means there said to the engine, and its ribbon opened (<see cref="ContextRibbon"/>). False where nothing is offered.</summary>
    public bool ShowContextRibbon(Point at)
    {
        Engine.MeantAt(at.ToLayout());
        if (BuildRibbon(at) is not { } ribbon) return false;

        ContextRibbon = new Popup { Child = ribbon, IsOpen = true };
        return true;
    }

    /// <summary>The ribbon a right-click opened, while it is open.</summary>
    public Popup? ContextRibbon { get; private set; }

    /// <summary>Writes <paramref name="text"/> at the caret as a palette key writes it, the caret walked back <paramref name="caretBack"/> into a template's first hole.</summary>
    public void Insert(string text, int caretBack = 0) => Engine.Editor.Insert(text, caretBack);

    /// <summary>Takes back the last step written.</summary>
    public void Undo() => Engine.Input(new ContentCommanded(ContentCommand.Undo));

    /// <summary>Lays what is shown again because something it reads and nothing watches has moved on — the data a binding reads.</summary>
    public void Refresh() => Engine.Refresh();

    /// <summary>Writes again the last step taken back.</summary>
    public void Redo() => Engine.Input(new ContentCommanded(ContentCommand.Redo));

    /// <summary>A key pressed with <paramref name="modifiers"/> held, as the control hands the engine a key.</summary>
    public bool Pressed(Key key, KeyModifiers modifiers) => Engine.Input(new ContentKey(AvaloniaInput.Editing(key), AvaloniaInput.Held(modifiers)));

    /// <summary>The keyboard given to the content with the caret in the first thing written in it — false where nothing is written to type into.</summary>
    public bool FocusFirstBlock()
    {
        Engine.KeyboardHeld(true);
        return Engine.TakeFirstBlock();
    }

    private static HeldKeys Held(KeyModifiers modifiers) =>
        (modifiers.HasFlag(KeyModifiers.Shift) ? HeldKeys.Shift : HeldKeys.None)
        | (modifiers.HasFlag(KeyModifiers.Control) ? HeldKeys.Control : HeldKeys.None)
        | (modifiers.HasFlag(KeyModifiers.Alt) ? HeldKeys.Alt : HeldKeys.None);
}
