using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;

using System.Windows.Media.Imaging;
using Nexaflow.Interaction;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Common.Dropping;
using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Visuals.Text.Surface;

/// <summary>
/// What was written here, so it can be taken back; and the clipboard, which is the application's.
///
/// <para>
/// <strong>The history is the engine's.</strong> An edit is whatever the language the caret was in made of a key, and what
/// it came to is a document — so a step back is that document as it was, put back and read again. This control only says
/// where it can be asked for (<see cref="EditHistory"/>).
/// </para>
/// <para>
/// <strong>Whether copying and pasting work is the page's, and what a copy holds is the engine's.</strong> The engine says what
/// a copy holds, because what is picked out and the language it was written in are both its. However a copy, a cut or a paste is
/// asked for — a key, the content's own menu, a block's Copy button — this control asks the page to do it
/// (<see cref="CopyingEvent"/>, <see cref="PastingEvent"/>) and does nothing itself: it neither reads nor writes a clipboard.
/// Where no page answers, nothing is copied, nothing cut and nothing pasted.
/// </para>
/// </summary>
public sealed partial class NexaTextSurface
{
    /// <summary>What was written here, which a host with buttons for undo and redo asks whether either can be done.</summary>
    public EditHistory History => _engine.EditedDocument.History;

    /// <summary>Whether there is anything to take back.</summary>
    public bool CanUndo => History.CanUndo;

    /// <summary>Whether anything taken back could be written again.</summary>
    public bool CanRedo => History.CanRedo;

    /// <summary>Takes back the last thing written.</summary>
    public void Undo() => _engine.Input(new ContentCommanded(ContentCommand.Undo));

    /// <summary>Writes again what was last taken back.</summary>
    public void Redo() => _engine.Input(new ContentCommanded(ContentCommand.Redo));

    /// <summary>
    /// What the engine says happened to what is written, said again to the page. A document loaded in its place is shown from where
    /// a reader starts it; anything else leaves the reader where they are.
    /// </summary>
    private void Written(ContentSourceChange change)
    {
        Prompted();

        RaiseEvent(new ContentSourceChangedEventArgs(SourceChangedEvent, change) { Source = this });
    }

    // ── The clipboard ───────────────────────────────────────────────────────

    /// <summary>
    /// Raised to ask the page to place a copy — what is chosen, or a block — however it was asked for. The page that places it says
    /// so with <see cref="ContentCopyingEventArgs.Placed"/>; where none does, nothing is copied, and a cut takes nothing away. A cut
    /// takes the words away only once the page says the copy is placed.
    /// </summary>
    public static readonly RoutedEvent CopyingEvent = EventManager.RegisterRoutedEvent(
        "Copying", RoutingStrategy.Bubble, typeof(EventHandler<ContentCopyingEventArgs>), typeof(NexaTextSurface));

    /// <summary>
    /// Raised to ask the page what a paste brings, however it was asked for. The page answers with
    /// <see cref="ContentPastingEventArgs.Pasted"/>, written at the caret once it comes; where none answers, nothing is pasted.
    /// </summary>
    public static readonly RoutedEvent PastingEvent = EventManager.RegisterRoutedEvent(
        "Pasting", RoutingStrategy.Bubble, typeof(EventHandler<ContentPastingEventArgs>), typeof(NexaTextSurface));

    /// <summary>Raised when something dragged in from elsewhere is let go here, to be told what it comes to. Whoever answers says, or takes it.</summary>
    public static readonly RoutedEvent DroppingEvent = EventManager.RegisterRoutedEvent(
        "Dropping", RoutingStrategy.Bubble, typeof(EventHandler<ContentDroppingEventArgs>), typeof(NexaTextSurface));

    public event EventHandler<ContentCopyingEventArgs> Copying
    {
        add => AddHandler(CopyingEvent, value);
        remove => RemoveHandler(CopyingEvent, value);
    }

    public event EventHandler<ContentPastingEventArgs> Pasting
    {
        add => AddHandler(PastingEvent, value);
        remove => RemoveHandler(PastingEvent, value);
    }

    /// <summary>Answers the copies the text inside <paramref name="page"/> asks for — every one of its controls, as their requests rise to it.</summary>
    public static void AddCopyingHandler(UIElement page, EventHandler<ContentCopyingEventArgs> handler) => page.AddHandler(CopyingEvent, handler);

    /// <summary>Answers the pastes the text inside <paramref name="page"/> asks for — every one of its controls, as their requests rise to it.</summary>
    public static void AddPastingHandler(UIElement page, EventHandler<ContentPastingEventArgs> handler) => page.AddHandler(PastingEvent, handler);

    /// <summary>Raised before anything written here changes, for a host that may refuse it.</summary>
    public static readonly RoutedEvent ChangingEvent = EventManager.RegisterRoutedEvent(
        "Changing", RoutingStrategy.Bubble, typeof(EventHandler<ContentChangingEventArgs>), typeof(NexaTextSurface));

    public event EventHandler<ContentChangingEventArgs> Changing
    {
        add => AddHandler(ChangingEvent, value);
        remove => RemoveHandler(ChangingEvent, value);
    }

    /// <summary>Raised to keep a picture of one block — what its corner's Save asks for. Whoever keeps it marks it handled.</summary>
    public static readonly RoutedEvent BlockSavingEvent = EventManager.RegisterRoutedEvent(
        "BlockSaving", RoutingStrategy.Bubble, typeof(EventHandler<ContentBlockSavingEventArgs>), typeof(NexaTextSurface));

    public event EventHandler<ContentBlockSavingEventArgs> BlockSaving
    {
        add => AddHandler(BlockSavingEvent, value);
        remove => RemoveHandler(BlockSavingEvent, value);
    }

    public event EventHandler<ContentDroppingEventArgs> Dropping
    {
        add => AddHandler(DroppingEvent, value);
        remove => RemoveHandler(DroppingEvent, value);
    }

    /// <summary>
    /// Asks the page to copy what is chosen — the whole of it, where nothing is — and says whether it took it on. What a copy holds
    /// is the engine's to say, because what is chosen and the language it is written in are both its.
    /// </summary>
    public bool CopySelection() => _engine.Input(new ContentCommanded(ContentCommand.Copy));

    /// <summary>Asks the page to copy what is chosen, then takes it away — but only once the page says it is placed, so nothing is lost.</summary>
    public bool Cut() => _engine.Input(new ContentCommanded(ContentCommand.Cut));

    // ── What the engine asks of this ────────────────────────────────────────

    /// <inheritdoc/>
    Task<bool>? IContentEvents.OnCopy(ContentCopy copy)
    {
        var asked = new ContentCopyingEventArgs(CopyingEvent, copy);
        RaiseEvent(asked);

        return asked.Placed;
    }

    /// <inheritdoc/>
    bool IContentEvents.OnPaste()
    {
        var asked = new ContentPastingEventArgs(PastingEvent);
        RaiseEvent(asked);

        if (asked.Pasted is not { } pasting) return false;

        _ = WriteWhenPastedAsync(pasting);
        return true;
    }

    /// <summary>Writes what the page says a paste brings at the caret, once it has come — while what is here can still be written.</summary>
    private async Task WriteWhenPastedAsync(Task<ContentPaste?> pasting)
    {
        if (await pasting is { } pasted && !IsReadOnly) Editor.WritePasted(pasted.Words, pasted.Markdown);
    }

    /// <inheritdoc/>
    LayoutPicture? IContentEvents.OnPicture(ContentPart block) => CapturePicture(block, Background) is { } picture ? WpfPicture.Of(picture) : null;

    /// <inheritdoc/>
    bool IContentEvents.OnBlockSave(ContentPart block)
    {
        var asked = new ContentBlockSavingEventArgs(BlockSavingEvent, block);
        RaiseEvent(asked);

        return asked.Handled;
    }

    /// <inheritdoc/>
    bool IContentEvents.OnNavigate(string url) => OpenLink(url);

    /// <summary>
    /// Page Up or Page Down the engine left to this: content shown whole is scrolled by whatever holds it, so the key is taken and nothing more
    /// is done — content that scrolls itself is paged by the engine and never asks.
    /// </summary>
    bool IContentEvents.OnPage(bool up) => true;

    /// <inheritdoc/>
    bool IContentEvents.OnBeforeChange(EditState from, EditState to)
    {
        var asked = new ContentChangingEventArgs(ChangingEvent, from, to);
        RaiseEvent(asked);

        return !asked.Refused;
    }
}

/// <summary>A copy the page is asked to place: what the engine says it holds, in every way a reader might want it pasted.</summary>
public sealed class ContentCopyingEventArgs(RoutedEvent routed, ContentCopy copy) : RoutedEventArgs(routed)
{
    /// <summary>What would be copied.</summary>
    public ContentCopy Copy { get; } = copy;

    /// <summary>
    /// The page placing the copy, and whether it was placed — set by the page that takes it on, which handles the request. A cut
    /// takes its words away only once this says true.
    /// </summary>
    public Task<bool>? Placed
    {
        get;
        set
        {
            field = value;
            Handled = true;
        }
    }
}

/// <summary>
/// A paste the page is asked for. The page answers with <see cref="Pasted"/> — what is on its clipboard, or anything else it makes
/// of a paste: a picture kept and linked, a file — which is written at the caret once it comes. Null there writes nothing.
/// </summary>
public sealed class ContentPastingEventArgs(RoutedEvent routed) : RoutedEventArgs(routed)
{
    /// <summary>What the paste brings, once it has come — set by the page that answers, which handles the request.</summary>
    public Task<ContentPaste?>? Pasted
    {
        get;
        set
        {
            field = value;
            Handled = true;
        }
    }
}

/// <summary>
/// What is written here about to change. A host that owns the words and will not have them written over sets
/// <see cref="Refused"/>, and nothing is written.
/// </summary>
public sealed class ContentChangingEventArgs(RoutedEvent routed, EditState from, EditState to) : RoutedEventArgs(routed)
{
    /// <summary>What is written now.</summary>
    public EditState From { get; } = from;

    /// <summary>What it would become.</summary>
    public EditState To { get; } = to;

    /// <summary>Set to refuse the change.</summary>
    public bool Refused { get; set; }

    private ContentChange? _change;

    /// <summary>What would be written: the change that makes <see cref="To"/> from <see cref="From"/>, in the offsets of what it is now.</summary>
    public ContentChange Change => _change ??= this.To.Document.ChangesFrom(this.From.Document).Forward;
}

/// <summary>One block asked to be kept as a picture. Whoever keeps it marks it handled.</summary>
public sealed class ContentBlockSavingEventArgs(RoutedEvent routed, ContentPart block) : RoutedEventArgs(routed)
{
    /// <summary>The block a picture is wanted of.</summary>
    public ContentPart Block { get; } = block;
}

/// <summary>
/// Something dragged in from elsewhere and let go, asked what it comes to. Whoever answers says it in words and in markdown,
/// or deals with it another way and marks it handled having said neither.
/// </summary>
public sealed class ContentDroppingEventArgs(RoutedEvent routed, IDragPayload data, Point at) : RoutedEventArgs(routed)
{
    /// <summary>What was dragged, as it was carried.</summary>
    public IDragPayload Data { get; } = data;

    /// <summary>Where it was let go, in the control's own coordinates.</summary>
    public Point At { get; } = at;

    /// <summary>What it comes to as plain words.</summary>
    public string? Words { get; set; }

    /// <summary>The same as markdown, where what was dragged was marked up.</summary>
    public string? Markdown { get; set; }
}
