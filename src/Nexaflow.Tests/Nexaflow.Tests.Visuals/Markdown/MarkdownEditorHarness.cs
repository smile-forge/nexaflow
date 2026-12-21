using System;
using Avalonia;
using Avalonia.Controls;

using Avalonia.Input;
using System.Reflection;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using System.Linq;
using Avalonia.Media;
using System.Collections.Generic;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Latex;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Layout.Maths;
using Nexaflow.Interaction;
using Nexaflow.Visuals.Avalonia.Common.Dropping;
using Nexaflow.Tests.Visuals.Dropping;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Prose;
using Nexaflow.Markdown.Engine.Latex;
using Nexaflow.Markdown.Editing;
using Nexaflow.IO.Documents;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KeyModifiers = Avalonia.Input.KeyModifiers;
using Avalonia.Media.Imaging;
using Avalonia.Headless;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// Driving a real <see cref="NexaTextSurface"/> that is written in, in a shown (off-screen) window — keys and text raised
/// as WPF raises them, and the clipboard answered as the application answers it.
///
/// <para>
/// Everything is said in terms of the document and an offset into what the host handed it, because that is what a test
/// knows: it wrote the markdown. Put the caret here, type that — nothing about the surface underneath has to be known.
/// </para>
/// </summary>
internal static class MarkdownEditorHarness
{
    /// <summary>
    /// Runs whatever the editor has queued. A heading scrolled to waits for the page to be laid out, so nothing has
    /// happened yet when the call returns. Waiting at a <em>lower</em> priority than the work is what makes this a wait
    /// rather than a race. On the UI thread that is its dispatcher; on a test thread of its own, the thread's turns.
    /// </summary>
    public static void Pump()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            // What is queued, then a frame — the headless platform paints only when its timer is told to tick — then what painting queued.
            Dispatcher.UIThread.RunJobs(DispatcherPriority.ContextIdle);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs(DispatcherPriority.ContextIdle);
        }
        else ThreadTurns.OnThisThread().Pump();
    }

    /// <summary>Shows an editor loaded with <paramref name="markdown"/>, runs <paramref name="test"/>, closes it — on the UI thread, where a
    /// control lives.</summary>
    /// <param name="configure">
    /// Applied before the text is loaded, for the properties that change what the document even is —
    /// <see cref="NexaTextSurface.WrittenIn"/> decides whether the text is a document or maths, so setting it afterwards
    /// would mean loading the text once as the wrong thing.
    /// </param>
    public static void Run(string markdown, Action<NexaTextSurface> test, Action<NexaTextSurface>? configure = null) => VisualsSession.OnUi(() =>
    {
        var editor = new NexaTextSurface
        {
            IsReadOnly = false,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Width = 600,
            Height = 400,
        };
        configure?.Invoke(editor);
        if (string.IsNullOrEmpty(editor.WrittenIn)) editor.WrittenIn = ContentLanguages.MarkdownLanguage;

        // Shown but never activated: the editor has to be in a shown window for keys to have somewhere to come from.
        var window = new Window
        {
            Width = 640, Height = 480, Content = editor, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Position = new PixelPoint(-2000, -2000),
        };

        // What the application does for every window, done for this one with a clipboard of its own — so a test that
        // copies does not reach into the machine's. And what a page that copies and pastes does with its text's requests.
        ClipboardRouter.SetClipboard(window, Memory);
        NexaTextSurface.AddCopyingHandler(window, (_, e) => e.Placed = ContentClipboard.PlaceAsync(Memory, e.Copy));
        NexaTextSurface.AddPastingHandler(window, (_, e) => e.Pasted = ContentClipboard.ReadAsync(Memory));

        try
        {
            Memory.Hold(null);
            window.Show();
            editor.UpdateLayout();
            editor.Document.Load(markdown);
            editor.UpdateLayout();

            editor.Focus();

            test(editor);
        }
        finally { window.Close(); }
    });

    /// <summary>
    /// Shows <paramref name="markdown"/> — content in <paramref name="language"/>, where that is said — on an engine of the test's own that holds
    /// the keyboard, and runs <paramref name="test"/>: for a test of what a key, a press or a drag comes to, said where it lands on the page.
    /// </summary>
    public static void Engine(string markdown, Action<ShownEngine> test, string language = ContentLanguages.MarkdownLanguage, bool readOnly = false, double room = 600)
    {
        var shown = new ShownEngine(markdown, language, readOnly: readOnly, room: room);
        shown.Engine.KeyboardHeld(true);

        test(shown);
    }

    /// <summary>Raises <paramref name="text"/> on the engine, as the control hands it what the keyboard typed.</summary>
    public static void RaiseTextInput(ShownEngine editor, string text) => editor.Engine.Input(new ContentText(text));

    /// <summary>Types <paramref name="text"/> one character at a time.</summary>
    public static void Type(ShownEngine editor, string text)
    {
        foreach (var character in text) RaiseTextInput(editor, character.ToString());
    }

    /// <summary>Presses <paramref name="key"/>, unmodified, as the control hands it a key.</summary>
    public static void RaiseKey(ShownEngine editor, Key key) => editor.Engine.Input(new ContentKey(AvaloniaInput.Editing(key)));

    /// <summary>Puts the caret <paramref name="at"/> characters into what was shown.</summary>
    public static void PlaceCaret(ShownEngine editor, int at) => editor.TakeCaret(Math.Clamp(at, 0, editor.Markdown.Length));

    /// <summary>Puts the caret at the start of the <paramref name="block"/>th block of the document.</summary>
    public static void CaretAtStartOf(ShownEngine editor, int block) => editor.TakeCaret(Blocked(editor.Markdown, block).Start);

    /// <summary>Puts the caret at the end of the <paramref name="block"/>th block of the document.</summary>
    public static void CaretAtEndOf(ShownEngine editor, int block)
    {
        var (start, length) = Blocked(editor.Markdown, block);
        editor.TakeCaret(start + length);
    }

    /// <summary>What is picked out, and whether anything is.</summary>
    public static (bool Any, string Text) Picked(ShownEngine editor) => (editor.Current.HasSelection, editor.SelectedText);

    /// <summary>The words drawn, in the order laid.</summary>
    public static string Showing(ShownEngine editor) =>
        string.Join("\n", editor.Laid.Root.SelfAndDescendants()
            .Where(piece => piece.Words is not null)
            .Select(piece => piece.Words!.Glyphs.Text));

    /// <summary>The <paramref name="index"/>th block of another language in the document — a diagram, a formula, a tune.</summary>
    public static DocumentBlock Block(ShownEngine editor, int index = 0) => new(editor, index);

    /// <summary>Every block of another language the document drew, in the order written — or the whole of it, where it is written in one.</summary>
    internal static IReadOnlyList<ContentPart> Blocks(ShownEngine editor)
    {
        var drawn = editor.Laid.Root.SelfAndDescendants()
            .Select(piece => piece.Part switch { ContentPart part => part, TexPart tex => tex.Of, _ => null })
            .OfType<ContentPart>()
            .ToList();

        // Nothing written yet is still the one block, and the one about to be written.
        if (editor.WrittenIn != ContentLanguages.MarkdownLanguage)
            return [drawn.Count == 0 ? ContentPart.Of(ContentNode.Shown(editor.Markdown)) : drawn[0].Ancestors().LastOrDefault() ?? drawn[0]];

        return [.. drawn
            .Where(part => ContentNested.Language(part) is not null || part.Kind == MarkdownKinds.Formula)
            .Distinct()
            .OrderBy(part => part.Start)];
    }

    /// <summary>The harness's own clipboard, which every editor it shows copies to and pastes from.</summary>
    private static readonly MemoryClipboard Memory = new();

    /// <summary>What the harness's clipboard holds — set to have something to paste.</summary>
    public static IDragPayload? Clipboard
    {
        get => Memory.Held;
        set => Memory.Hold(value);
    }

    /// <summary>Raises a genuine keystroke's worth of text on the editor.</summary>
    public static void RaiseTextInput(NexaTextSurface editor, string text) =>
        editor.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = text });

    /// <summary>Types <paramref name="text"/> into the editor one character at a time.</summary>
    public static void Type(NexaTextSurface editor, string text)
    {
        foreach (var character in text) RaiseTextInput(editor, character.ToString());
    }

    /// <summary>
    /// Presses <paramref name="key"/> on the editor — a real key-down, tunnelling and bubbling as the keyboard's does, because Space
    /// and Enter are decided by the key and never reach the document as typed text.
    /// </summary>
    /// <remarks>Unmodified presses only; anything that turns on a modifier belongs in a UI journey, where the keys are real.</remarks>
    public static void RaiseKey(NexaTextSurface editor, Key key)
    {
        if (TopLevel.GetTopLevel(editor) is null) throw new InvalidOperationException("the editor must be in a shown window");

        editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = KeyModifiers.None });
    }

    /// <summary>Puts the caret <paramref name="at"/> characters into the markdown the editor was handed.</summary>
    public static void PlaceCaret(NexaTextSurface editor, int at) =>
        editor.TakeCaret(Math.Clamp(at, 0, editor.Document.ToString().Length));

    /// <summary>Puts the caret at the start of the <paramref name="block"/>th block of the document.</summary>
    public static void CaretAtStartOf(NexaTextSurface editor, int block) => editor.TakeCaret(Blocked(editor.Markdown, block).Start);

    /// <summary>Puts the caret at the end of the <paramref name="block"/>th block of the document.</summary>
    public static void CaretAtEndOf(NexaTextSurface editor, int block)
    {
        var (start, length) = Blocked(editor.Markdown, block);
        editor.TakeCaret(start + length);
    }

    /// <summary>Where the <paramref name="index"/>th block of the document is written, its line endings left off.</summary>
    private static (int Start, int Length) Blocked(string source, int index)
    {
        var blocks = Nexaflow.Markdown.Engine.MarkdownBlocks.Split(source);
        var from = 0;

        for (var at = 0; at < blocks.Count; at++)
        {
            var found = source.IndexOf(blocks[at], from, StringComparison.Ordinal);
            Assert.IsTrue(found >= 0, $"block {at} is in the document");

            if (at == index) return (found, blocks[at].TrimEnd('\n', '\r').Length);

            from = found + blocks[at].Length;
        }

        Assert.Fail($"the document has no block {index}");
        return default;
    }

    /// <summary>Whether the editor has the keyboard.</summary>
    public static bool HasKeyboard(NexaTextSurface editor) => editor.IsKeyboardFocusWithin;

    /// <summary>How far down the editor's view stands, how tall its page is, and how tall the view.</summary>
    public static (double Offset, double Extent, double Viewport) Scrolled(NexaTextSurface editor) =>
        (editor.VerticalOffset, editor.ExtentHeight, editor.ViewportHeight);

    /// <summary>The text the editor is showing, as a reader reads it — every run of words on the page, in order.</summary>
    public static string Showing(NexaTextSurface editor) =>
        string.Join("\n", editor.LaidOut.Root.SelfAndDescendants()
            .Where(piece => piece.Words is not null)
            .Select(piece => piece.Words!.Glyphs.Text));

    /// <summary>How tall a line of the document's body text is drawn — what a change of text size shows up as.</summary>
    public static double BodyHeight(NexaTextSurface editor) =>
        editor.LaidOut.Root.SelfAndDescendants()
            .First(piece => piece.Kind == LayoutPieces.Words && piece.Words is { Maps: true })
            .Bounds.Height;

    /// <summary>Sweeps a selection over everything the editor is showing.</summary>
    public static void SelectAll(NexaTextSurface editor) => editor.SelectAll();

    /// <summary>What is picked out in the editor, and whether anything is.</summary>
    public static (bool Any, string Text) Picked(NexaTextSurface editor) =>
        (editor.Current.HasSelection, editor.SelectedText);

    /// <summary>Picks out everything written.</summary>
    public static void SelectAll(ShownEngine editor) => editor.Engine.Input(new ContentCommanded(ContentCommand.SelectAll));

    /// <summary>Every block of another language the surface drew, in the order written.</summary>
    internal static IReadOnlyList<ContentPart> Blocks(NexaTextSurface editor) =>
        [.. editor.LaidOut.Root.SelfAndDescendants()
            .Select(piece => piece.Part switch { ContentPart part => part, TexPart tex => tex.Of, _ => null })
            .OfType<ContentPart>()
            .Where(part => ContentNested.Language(part) is not null || part.Kind == MarkdownKinds.Formula)
            .Distinct()
            .OrderBy(part => part.Start)];

    /// <summary>The first thing of its kind the editor drew, or null where it drew none.</summary>
    public static T? Drawn<T>(Visual root) where T : Visual => root.GetSelfAndVisualDescendants().OfType<T>().FirstOrDefault();
}

/// <summary>
/// One block of another language in a document being written — a diagram, a formula — looked at on its own: its text,
/// the caret in it, what it could not read, and the presses and choices made on it.
///
/// <para>
/// <strong>In the document's own offsets.</strong> A block is laid at the offset its source starts at, so everything it
/// drew names the characters of the document, and the caret, a hole and a word found by searching the source all agree
/// without anything being moved. <see cref="Latex"/> is the block's own text, for a test that wrote nothing else.
/// </para>
/// <para>
/// Found again each time it is asked, by its place among the blocks: an edit reads the whole document again, and the
/// parts it was read into last time are not the ones there now. Every point handed over is where something stands on the
/// page, as the laid tree says.
/// </para>
/// </summary>
internal sealed class DocumentBlock(ShownEngine editor, int index)
{
    /// <summary>The part of the document the block was written as, delimiters and all.</summary>
    public ContentPart Holder
    {
        get
        {
            var blocks = MarkdownEditorHarness.Blocks(editor);
            Assert.IsTrue(blocks.Count > index, $"the document drew block {index} of another language");

            return blocks[index];
        }
    }

    /// <summary>Where the block's own text begins in the document.</summary>
    public int Start => Body.Start;

    /// <summary>Where the block's own text ends in the document — before the line ending its closing delimiter stands after.</summary>
    public int End
    {
        get
        {
            var (start, length) = ContentNested.Own(Body);
            return start + length;
        }
    }

    private ContentPart Body => Holder.Part(Roles.Body) ?? Holder;

    /// <summary>The whole document, as the block's offsets are counted.</summary>
    public string Source => editor.Markdown;

    /// <summary>
    /// Where the text a host would call the block's begins: in one block of a language, the host's own text; in a
    /// document, the block's.
    /// </summary>
    public int Origin => editor.WrittenIn == ContentLanguages.MarkdownLanguage ? Start : 0;

    /// <summary>The block's own text — a formula's LaTeX, a diagram's lines — as a host would be handed it.</summary>
    public string Latex => editor.WrittenIn == ContentLanguages.MarkdownLanguage ? editor.Markdown.Substring(Start, End - Start) : editor.Markdown;

    /// <summary>What is laid, which a block is pieces of.</summary>
    public Laid Laid => editor.Laid;

    /// <summary>What the block could not read.</summary>
    public IReadOnlyList<LayoutDiagnostic> Diagnostics
    {
        get
        {
            var holder = Holder;
            return [.. editor.Laid.Trouble.Where(trouble => trouble.Start >= holder.Start && trouble.Start + trouble.Length <= holder.End)];
        }
    }

    public bool IsReadOnly => editor.IsReadOnly;

    /// <summary>Where the caret is, in the document.</summary>
    public int Caret => editor.Caret;

    /// <summary>Whether the caret is in this block.</summary>
    public bool HasCaret => editor.HasCaret && Caret >= Start && Caret <= End;

    public bool ShowsCaret => editor.ShowsCaret && Caret >= Start && Caret <= End;

    /// <summary>The stretch shown as written, counted from <see cref="Origin"/>.</summary>
    public (int Start, int Length)? ShownAsWritten =>
        editor.ShownAsWritten is { } shown ? (shown.Start - Origin, shown.Length) : null;

    /// <summary>Where what is being carried would go into is outlined, where its language outlines it rather than showing the result.</summary>
    public LayoutRect? Marking => editor.Marking;

    /// <summary>Whether what is being carried is shown as the content would read once let go.</summary>
    public bool ShowsCarriedResult => editor.ShowsCarriedResult;

    public int SelectionLength => editor.SelectionLength;

    public string SelectedText => editor.SelectedText;

    public IReadOnlyList<(int Start, int Length)> Selection => editor.Selection;

    public void TakeCaret(int offset) => editor.TakeCaret(offset);

    public bool MoveCaret(bool forward, bool extend = false) => editor.MoveCaret(forward, extend);

    public void Select(int start, int length) => editor.Select(start, length);

    /// <summary>Picks out the whole of the block's own text.</summary>
    public void SelectAll() => editor.Restore(editor.Current.Select(Origin, Latex.Length));

    public void BeginPointerSelect(Point at) => editor.BeginPointerSelect(at);

    public void BeginPointerSelect(Point at, KeyModifiers modifiers) => editor.BeginPointerSelect(at, modifiers);

    public void ExtendPointerSelect(Point at) => editor.ExtendPointerSelect(at);

    public void EndPointerSelect() => editor.EndPointerSelect();

    /// <summary>What the pointer shows over a point on the page.</summary>
    public PointerShape PointerAt(Point at) => editor.PointerAt(at);

    /// <summary>A picture of the block as it is on the page.</summary>
    public Bitmap? Picture(IBrush? ground = null) =>
        AvaloniaPainter.Painted(editor.Laid.Root, editor.Engine.Places.Where(Holder), 1, AvaloniaStyles.Dark.Text.Brush(), ground, 96, 96);
}
