using System;



using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Lines;
using Nexaflow.Markdown.Engine.Editing;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// The keys: each one taken as the one thing it means, which the language the caret is in then makes whatever it makes of —
/// and what was written, so it can be taken back.
///
/// <para>
/// <strong>Nothing here knows what a key does to the document.</strong> Enter is a settle, Backspace is a backspace; whether
/// that starts a list item, a pie slice or nothing at all is the language's to say, which is why a formula and a sentence
/// written on the same page answer the same key differently without this code having a case for either.
/// </para>
/// <para>
/// <strong>The history is the engine's.</strong> An edit is whatever a key came to in the language it landed in, made as one change
/// to the document — so a step back is the change that undoes it, made and read again (<see cref="EditHistory"/>). An edit to a
/// formula and an edit to a paragraph are the same thing to take back.
/// </para>
/// </summary>
public sealed partial class ContentEngine : IContentEditorView
{
    /// <summary>
    /// The document this shows and writes in, with what was written so it can be taken back — the page's, where the page handed one
    /// over (<see cref="EditedDocument"/>), and otherwise one of its own, made the first time it is asked for.
    /// </summary>
    private EditedDocument? _edited;

    /// <summary>Whether this is writing in the document itself, so the change it hears back is its own and not to be taken up.</summary>
    private bool _taking;

    /// <summary>The content as it stood after the last thing written, which is where the next step starts from.</summary>
    private EditState _last = new(0);

    /// <summary>Whether the last key was a space already written, so the text it also arrives as is passed over.</summary>
    private bool _spaced;

    private bool _holdsWritten;

    /// <summary>
    /// What the reader did, done. True where it meant something here; false leaves it to whatever else wants it — Tab to the
    /// next field, say.
    /// </summary>
    public bool Input(ContentInput input) => input switch
    {
        ContentKey key => Pressed(key.Key, key.Modifiers),
        ContentText text => Typed(text.Text),
        ContentCommanded commanded => Commanded(commanded.Command),
        _ => Pointed(input),
    };

    /// <summary>Raised when the source changed — written, taken back, written again, or put there by whatever shows it.</summary>
    public event EventHandler<ContentSourceChange>? SourceChanged;



    /// <summary>What a key means here, done.</summary>
    private bool Pressed(EditingKey key, HeldKeys modifiers)
    {
        _spaced = false;

        var shift = (modifiers & HeldKeys.Shift) != 0;
        var ctrl = (modifiers & HeldKeys.Control) != 0;

        // Alt with Shift and an arrow picks out a block of columns, in content laid line by line.
        if ((modifiers & HeldKeys.Alt) != 0 && shift && key is EditingKey.Left or EditingKey.Right or EditingKey.Up or EditingKey.Down && this.Lined)
        {
            this.ColumnStep(key);
            return true;
        }

        if (ctrl) return Commanded(key, shift);

        switch (key)
        {
            case EditingKey.Left or EditingKey.Right:
                MoveCaret(forward: key == EditingKey.Right, extend: shift);
                return true;

            case EditingKey.Up or EditingKey.Down:
                MoveCaretVertically(up: key == EditingKey.Up, extend: shift);
                return true;

            case EditingKey.Home or EditingKey.End:
                Along(end: key == EditingKey.End, extend: shift);
                return true;

            // What is picked out goes first; then a block shown as written is drawn again, keeping what was written in it.
            case EditingKey.Escape:
                if (!this.State.HasSelection) return LetGo();
                ClearSelection();
                return true;

            // A step up or down of whatever the content makes one of — an octave, in a tune — and failing that a page of
            // whatever shows it. Above the question of writing, because paging a document nobody may write in still pages it.
            case EditingKey.PageUp or EditingKey.PageDown:
                return Stepped(key == EditingKey.PageUp) || View.Paged(key == EditingKey.PageUp) || this.Events?.OnPage(key == EditingKey.PageUp) == true;
        }

        if (_readOnly) return false;

        switch (key)
        {
            case EditingKey.Back:
                Backspace();
                return true;

            // Shift+Delete and Shift+Insert: the older keys for cutting and pasting.
            case EditingKey.Delete when shift:
                return Cut();

            case EditingKey.Delete:
                Delete();
                return true;

            // A line broken inside what is being written — the language's to say how.
            case EditingKey.Enter when shift:
                Break();
                return true;

            case EditingKey.Enter or EditingKey.Space:
                Settle(key == EditingKey.Enter ? "\n" : " ");
                _spaced = key == EditingKey.Space;
                return true;

            // On to the next place to write in, where the language says; otherwise through the holes a construct left while any
            // remain; otherwise Tab is the window's, to move on with.
            case EditingKey.Tab:
                return Tabbed(forward: !shift) || SelectNextPlaceholder(forward: !shift);

            // Something new where the caret is, where the language has something to put there.
            case EditingKey.Insert when !shift:
                return Inserted();

            case EditingKey.Insert:
                return Paste();

            default:
                return false;
        }
    }

    /// <summary>A step up or down where the language it landed in makes one, and false where it does not.</summary>
    private bool Stepped(bool up)
    {
        if (_readOnly) return false;
        if (Edited(up ? EditKind.Raising : EditKind.Lowering, string.Empty, Landing) is not { } stepped) return false;

        Rewrite(stepped, notify: true);
        return true;
    }

    /// <summary>What a key held with Ctrl means.</summary>
    private bool Commanded(EditingKey key, bool shift)
    {
        switch (key)
        {
            case EditingKey.A:
                return Commanded(ContentCommand.SelectAll);

            case EditingKey.Home or EditingKey.End:
                MoveCaretTo(key == EditingKey.End ? this.Parser.LengthWritten : 0, extend: shift);
                return true;

            // A word along, or back: to the next start of a word, a run of punctuation, or a line.
            case EditingKey.Left or EditingKey.Right:
                MoveCaretTo(this.WordStep(forward: key == EditingKey.Right), extend: shift);
                return true;

            // Above the question of writing: what is only being looked at can still be picked out and copied.
            case EditingKey.C or EditingKey.Insert:
                return Commanded(ContentCommand.Copy);
        }

        if (_readOnly) return false;

        switch (key)
        {
            case EditingKey.Z when shift:
            case EditingKey.Y:
                return Commanded(ContentCommand.Redo);

            case EditingKey.Z:
                return Commanded(ContentCommand.Undo);

            // Strong and emphasised are the language's to write, where it has a way to say them.
            case EditingKey.B or EditingKey.I:
                return Marked(key == EditingKey.B ? EditKind.Emboldening : EditKind.Emphasising);

            // A word taken out, after the caret or before it.
            case EditingKey.Back or EditingKey.Delete:
                return Worded(forward: key == EditingKey.Delete);

            case EditingKey.X:
                return Commanded(ContentCommand.Cut);

            case EditingKey.V:
                return Commanded(ContentCommand.Paste);

            default:
                return false;
        }
    }

    /// <summary>
    /// A window's command (<see cref="ContentCommand"/>) done — whatever menu, button or key gave it. Picking out and copying are for content only
    /// read too; everything that writes is not, and is refused there.
    /// </summary>
    private bool Commanded(ContentCommand command)
    {
        switch (command)
        {
            case ContentCommand.SelectAll:
                SelectAll();
                return true;

            case ContentCommand.Copy:
                return Copied();
        }

        if (_readOnly) return false;

        switch (command)
        {
            case ContentCommand.Undo:
                Undo();
                return true;

            case ContentCommand.Redo:
                Redo();
                return true;

            case ContentCommand.Cut:
                return Cut();

            case ContentCommand.Paste:
                return Paste();

            case ContentCommand.Delete:
                return Delete();

            default:
                return false;
        }
    }

    /// <summary>What the language the caret is in makes of <paramref name="kind"/> — and false, leaving the key to whatever else wants it, where it makes nothing.</summary>
    private bool Marked(EditKind kind)
    {
        if (Edited(kind, string.Empty, Landing) is not { } marked) return false;

        Rewrite(marked, notify: true);
        return true;
    }

    /// <summary>The word after the caret taken out, or the one before it — what is picked out, where anything is.</summary>
    private bool Worded(bool forward)
    {
        if (this.WordTaken(forward) is not { } taken) return true;

        // A word at a time is a step at a time to take back, never joined to the typing either side of it.
        this.History.Break();
        Rewrite(taken, notify: true);
        this.History.Break();

        return true;
    }

    /// <summary>
    /// What Ctrl+Backspace, or Ctrl+Delete, comes to: what is picked out taken, or the word from the caret to where a step by words lands — told
    /// the language as taking out what is picked out, so a language whose words are not the source takes them as it writes them.
    /// </summary>
    private ContentChange? WordTaken(bool forward)
    {
        var over = this.State;

        if (!over.HasSelection)
        {
            var edge = this.WordStep(forward);
            if (edge == over.Caret) return Edited(forward ? EditKind.Deleting : EditKind.Erasing, string.Empty, Landing);

            over = over.Select(Math.Min(edge, over.Caret), Math.Abs(edge - over.Caret));
        }

        var landing = this.LandingOn(over);
        return Edited(EditKind.Erasing, string.Empty, landing) ?? ByDefault(EditKind.Erasing, string.Empty, landing);
    }

    /// <summary>
    /// Where a step by words from the caret lands: in the words drawn, where the content reads as drawn; otherwise in what the content was read
    /// from about the caret — and past the end of that, the next place the page has a stop.
    /// </summary>
    private int WordStep(bool forward)
    {
        var caret = this.State.Caret;
        var to = ReadsAsDrawn
            ? DrawnWords.WordEdge(caret, forward) ?? caret
            : ContentWordEdges.Next(Reached(Landing, default).Root, caret, forward);

        return to != caret ? to : _laid.Root.CaretPlacePast(caret, forward)?.Offset ?? caret;
    }

    /// <summary>Whether the content is laid line by line — code, or text shown as typed — where a block of columns can be picked out.</summary>
    internal bool Lined => Language(_named).Builder.IsSubclassOf(typeof(LinedBuilder));

    /// <summary>The block of columns picked out stretched a column across or a line up or down — begun at the caret, where none is picked out.</summary>
    private void ColumnStep(EditingKey key)
    {
        var (anchor, caret) = this.State.Selected is ColumnRanges block
            ? (block.Anchor, block.Caret)
            : (this.BlockPlaceOf(this.State.Caret), this.BlockPlaceOf(this.State.Caret));

        caret = key switch
        {
            EditingKey.Left => (caret.Row, Math.Max(0, caret.Column - 1)),
            EditingKey.Right => (caret.Row, caret.Column + 1),
            EditingKey.Up => (caret.Row - 1, caret.Column),
            _ => (caret.Row + 1, caret.Column),
        };

        Apply(this.ColumnsBetween(anchor, caret), notify: false);
    }

    /// <summary>Characters typed, written one at a time as the language they land in takes each.</summary>
    private bool Typed(string text)
    {
        if (_readOnly || string.IsNullOrEmpty(text)) return false;

        // A space was already written by the key that made it, as a settle — the character it also arrives as is not a second one.
        if (_spaced && text == " ") { _spaced = false; return true; }

        foreach (var character in text)
        {
            // Control characters arrive as text too — a backspace, an escape — and are keys, handled as keys.
            if (char.IsControl(character)) continue;

            Write(character.ToString());
        }

        return true;
    }

    /// <summary>
    /// Picks out everything written. Exactly that, rather than grown out to the constructs it covers, which in content shown
    /// inside another would reach its delimiters too.
    /// </summary>
    internal void SelectAll() => Apply(this.State.Select(0, this.Parser.LengthWritten), notify: false);

    /// <summary>Home and End: the caret to the start or the end of the row it stands on (<see cref="LayoutQuery.RowEdge"/>).</summary>
    private void Along(bool end, bool extend)
    {
        if (_laid.Root.RowEdge(this.State.Caret, end) is { } edge) MoveCaretTo(edge, extend);
    }

    /// <summary>
    /// Draws again whatever is shown as written — except where the whole of it is held so (<see cref="HoldsWritten"/>), which
    /// is not the reader's to let go of. False where nothing was shown.
    /// </summary>
    private bool LetGo()
    {
        if (this.State.Raw is null || _holdsWritten) return false;

        Apply(this.State.Settled(), notify: false);
        return true;
    }

    // ── Shown as written ────────────────────────────────────────────────────

    /// <summary>
    /// Holds the whole content shown as the characters written rather than what they draw, or lets go of it (<see cref="ShownAs.AsWritten"/>) —
    /// for when the drawing itself is the trouble, a formula that will not set. Everything else about writing in it carries on as it was.
    /// </summary>
    private void HoldWritten(bool holds)
    {
        if (_holdsWritten == holds) return;

        _holdsWritten = holds;

        // Let go of only what this held open: a command being spelled is the writer's, and stays shown as they spell it.
        Apply(holds || this.State.Raw != Whole() ? this.State : this.State with { Raw = null }, notify: false);
    }

    /// <summary>
    /// Whether a line of the content shown too long for the room carries on in rows beneath (<see cref="LayoutHost.WrapsLines"/>): text
    /// shown as typed, rather than laid as its language lays it (<see cref="ShownAs.WrapsLines"/>).
    /// </summary>
    private bool _wrapsLines;

    /// <summary><paramref name="next"/>, held shown as written where the whole content is.</summary>
    private EditState Held(EditState next) => _holdsWritten ? next with { Raw = Whole() } : next;

    /// <summary>All that is written, shown as written.</summary>
    private RawZone Whole() => new(0, this.Parser.LengthWritten);

    // ── What was written ────────────────────────────────────────────────────

    /// <summary>What was written, which a host with buttons for undo and redo asks whether either can be done.</summary>
    internal EditHistory History => this.EditedDocument.History;

    /// <summary>
    /// The document this shows and writes in. Handed over by the page that holds it, it is taken up as it stands — shown afresh, as
    /// a document loaded is — and a change the page makes to it later is taken up as it comes (<see cref="Elsewhere"/>).
    /// </summary>
    public EditedDocument EditedDocument
    {
        get => _edited ?? this.Holding(new EditedDocument());
        set
        {
            if (ReferenceEquals(value, _edited)) return;

            if (_edited is not null)
            {
                _edited.Changed -= this.Elsewhere;
                _edited.WritesThrough = null;
            }

            var before = this.State;
            var was = _source?.Source ?? value.Current;
            this.Holding(value);
            this.Unadopted(value);
            var parser = this.Rooted(Language(_named), _named, value.Current);

            // Once the content is shown, taken up where reading starts — as a fresh start puts it (RaiseSourceChanged) — so the document is
            // laid once, there, rather than at its top and then again where the caret goes.
            var caret = _shownAs is not null && !ViewHandedOver ? WhereReadingStarts(parser.LengthWritten) : 0;
            this.Apply(new EditState(caret), notify: false, from: before);
            _last = this.State;

            RaiseSourceChanged(new ContentSourceChange(was, value.Current, this.State, ContentChangeKind.Loaded));
        }
    }

    private EditedDocument Holding(EditedDocument edited)
    {
        _edited = edited;
        edited.Changed += this.Elsewhere;

        // What the page writes in it is written here, through the source's parser.
        edited.WritesThrough = this.FromPage;

        return edited;
    }

    /// <summary>
    /// The page wrote <paramref name="change"/> in the document: written through the source's parser as a step of its own that can be taken
    /// back — whether or not anybody may write in what is shown, since the document is the page's — with the caret and what is picked out
    /// standing as <paramref name="picked"/> says.
    /// </summary>
    private void FromPage(ContentChange change, PickedAfter picked) => this.Replacing(picked switch
    {
        PickedAfter.Kept => change with { Caret = this.State.Caret, PicksOut = this.State.Selection, Raw = null },
        PickedAfter.Cleared => change with { Caret = 0, PicksOut = [], Raw = null },
        _ => change with { Caret = change.Carried(this.State.Caret, leansAfter: true) },
    });

    /// <summary>The view of the document this shows: a page's, where it handed one over (<see cref="Editor"/>), and otherwise one made here.</summary>
    private ContentEditor? _editor;

    /// <summary>Whether the view of the document was made here, and so is let go of here.</summary>
    private bool _ownsEditor;

    private void OnRemarked(object? sender, EventArgs args) => Tell(ContentChanged.Marks);

    /// <summary>Something was folded away or opened in the view of the document: laid again, without what is folded.</summary>
    private void OnFolded(object? sender, EventArgs args) => this.Relay();

    /// <summary>
    /// What the content says can be folded — a code reading's own syntax, as last parsed and carried here — in order; nothing for content that
    /// folds nothing, or before anything is laid.
    /// </summary>
    public IReadOnlyList<(int Start, int End)> Foldable() =>
        ShownSyntax is Code.CodeSyntax syntax ? syntax.Folds() : [];

    /// <summary>What the shown content was last read as, where one reading holds all of it — what the marks over it ask of it.</summary>
    internal IReadingSyntax? ShownSyntax => _shown?.LaidSyntax;

    IReadOnlyList<(int Start, int End)> IContentEditorView.Foldable() => this.Foldable();

    /// <summary>
    /// The view of the document this shows — where the caret is, what is picked out, which lines are on the page — which a page holds to read
    /// and move them. Handed over, it is taken up with the document it is a view of; otherwise one is made the first time it is asked for.
    /// </summary>
    public ContentEditor Editor
    {
        get
        {
            if (_editor is { } editor && ReferenceEquals(editor.Document, this.EditedDocument)) return editor;

            this.Adopt(new ContentEditor(this.EditedDocument), owned: true);
            return _editor!;
        }
        set
        {
            if (ReferenceEquals(value, _editor)) return;

            this.EditedDocument = value.Document;
            var before = this.State;
            this.Adopt(value, owned: false);

            // Shown from where the view stands — where the page put the caret before anything showed it.
            this.Apply(value.State, notify: false, from: before);
        }
    }

    /// <summary>The view of the document this shows, where one has been asked for or handed over — null where nothing has.</summary>
    public ContentEditor? EditorIfAny => _editor;

    /// <summary>Whether the view of the document was handed over by a page that holds it, rather than made here — so where its caret is, is the page's to say.</summary>
    internal bool ViewHandedOver => _editor is not null && !_ownsEditor;

    private void Adopt(ContentEditor editor, bool owned)
    {
        this.Unadopted(null);

        (_editor, _ownsEditor) = (editor, owned);
        editor.Attach(this);
        editor.Marks.Changed += this.OnRemarked;
        editor.Folds.Changed += this.OnFolded;
    }

    /// <summary>Lets go of the view of the document, where it is not a view of <paramref name="document"/>.</summary>
    private void Unadopted(EditedDocument? document)
    {
        if (_editor is not { } editor || ReferenceEquals(editor.Document, document)) return;

        editor.Detach(this);
        editor.Marks.Changed -= this.OnRemarked;
        editor.Folds.Changed -= this.OnFolded;
        if (_ownsEditor) editor.Dispose();

        _editor = null;
    }

    void IContentEditorView.Take(EditState next)
    {
        var picked = this.State.Selection;

        this.Apply(next, notify: false);

        // What the page picks out through its editor is said as what the reader picks out is: one report, whoever chose it.
        if (!this.State.Selection.SequenceEqual(picked)) Chosen();
    }

    void IContentEditorView.Write(ContentChange change) => this.Replace(change);

    void IContentEditorView.Undo() => this.Undo();

    void IContentEditorView.Redo() => this.Redo();

    /// <summary>What the source comes to as its language counts it: asked of its root parser, which alone reads it, with where the caret stands.</summary>
    SourceStats IContentEditorView.Stats() => this.Parser.Stats(this.State.Caret);

    /// <summary>What is written, asked of the parser of the source it shows — what a view of it, its margins and a screen reader ask.</summary>
    public IWrittenSource Written => this.Parser;

    void IContentEditorView.Make(ContentEditing edit)
    {
        switch (edit)
        {
            case ContentEditing.Insert insert:
                Insert(insert.Text, insert.CaretBack);
                break;

            case ContentEditing.Wrap wrap:
                Wrap(wrap.Before, wrap.After);
                break;

            case ContentEditing.Paste pasted:
                WritePasted(pasted.Words, pasted.Markdown);
                break;

            case ContentEditing.WriteAsGiven given:
                WriteAsGiven(given.Change);
                break;

            case ContentEditing.TakeCaret taking:
                TakeCaret(taking.Offset);
                break;
        }
    }

    void IContentEditorView.ShowLine(int line, ShownPlace place) => Tell(new ContentChanges(ContentChanged.Line) { Line = (line, place) });

    /// <summary>
    /// The page loaded another document, or its window onto a file took in or let go of a stretch: what it holds now is taken up, with the
    /// caret carried through the change, and said again as this engine's change, so whatever shows the content hears it as it hears everything
    /// else. A version made from the source by a change of the window's is taken up by the source's parser, which reads again from that change
    /// (<see cref="Rooted"/>); any other is another source, read from nothing.
    /// </summary>
    private void Elsewhere(object? sender, ContentSourceChange change)
    {
        if (_taking) return;

        var caret = change.Kind == ContentChangeKind.Loaded ? 0 : change.Change.Carried(this.State.Caret, leansAfter: true);

        // What was written elsewhere is taken up by the parser of what is shown — read again from the change, as anything written here is.
        this.Rooted(Language(_named), _named, change.After);
        this.Apply(new EditState(caret), notify: false);
        _last = this.State;

        RaiseSourceChanged(new ContentSourceChange(change.Before, change.After, this.State, change.Kind));
    }

    /// <summary>
    /// Has <paramref name="parser"/> take up <paramref name="written"/>, a version of its source the page's window onto a file made — every window
    /// reading from it taking in what the background read of the version before first, and reading on from the new one after. False where the
    /// parser cannot take it up, and reads nothing of it.
    /// </summary>
    private void Adopting(SourceParser parser, ContentDocument written)
    {
        ContentWindow?[] reading = [_window is { } window && parser.Keeps(window.Parser) ? window : null,
                                    _whole is { } whole && parser.Keeps(whole.Parser) && !ReferenceEquals(whole, _window) ? whole : null];

        foreach (var read in reading)
        {
            if (read is null) continue;

            read.Reading?.Cancel();
            Received(read);
        }

        parser.Adopted(written);

        foreach (var read in reading) read?.Restarted();
    }

    /// <summary><paramref name="write"/>, done to the document as this engine's own writing, so the change it raises is not taken up again.</summary>
    private T Taking<T>(Func<T> write)
    {
        _taking = true;
        try { return write(); }
        finally { _taking = false; }
    }

    /// <summary>Takes back the last thing written.</summary>
    internal void Undo()
    {
        // A step outside the window onto a file is brought into it first, which is taken up as any change made elsewhere.
        this.EditedDocument.ReachUndo();
        Stepping(this.EditedDocument.Undoing(), ContentChangeKind.Undone);
    }

    /// <summary>Writes again what was last taken back.</summary>
    internal void Redo()
    {
        this.EditedDocument.ReachRedo();
        Stepping(this.EditedDocument.Redoing(), ContentChangeKind.Redone);
    }

    /// <summary>
    /// Takes <paramref name="step"/> back or forward: its change — the one the step keeps, the same object every time it is taken — written
    /// through the source's parser as every change is, and the caret, what is picked out and what is shown as written put back as the step
    /// had them.
    /// </summary>
    private void Stepping((ContentChange Change, EditState Place)? step, ContentChangeKind kind)
    {
        if (step is not var (change, place) || this.Rewrote(change) is not { } rewrite) return;

        var was = this.EditedDocument.Current;
        Apply(place, notify: false);

        this.Taking(() =>
        {
            this.EditedDocument.TookStep(this.State, rewrite.Source, kind);
            return true;
        });

        _last = this.State;
        RaiseSourceChanged(new ContentSourceChange(was, rewrite.Source, this.State, kind));
    }

    /// <summary>
    /// Writes <paramref name="change"/> as though it had been typed — one step to take back — for an edit made on the reader's behalf:
    /// something dropped or pasted, a block put in by the host. <paramref name="then"/>, where given, is where the edit leaves the caret and
    /// what is picked out, from what the change wrote.
    /// </summary>
    internal void Replace(ContentChange change, Func<EditState, EditState>? then = null)
    {
        if (_readOnly) return;

        this.Replacing(change, then);
    }

    /// <summary>Writes <paramref name="change"/> as a step of its own (<see cref="Replace"/>), whoever may write in what is shown.</summary>
    private void Replacing(ContentChange change, Func<EditState, EditState>? then = null)
    {
        var was = this.EditedDocument.Current;
        if (change.Writes.Count == 0 || this.Rewritten(change) is not { } next) return;

        this.History.Break();
        Apply(then?.Invoke(next) ?? next, notify: false);
        Recorded(ContentChangeKind.Replaced);
        this.History.Break();

        RaiseSourceChanged(new ContentSourceChange(was, this.Parser.Source, this.State, ContentChangeKind.Replaced));
    }

    /// <summary>What is here now is where the next step starts from, whatever was written before it.</summary>
    private void Begin()
    {
        this.History.Break();
        _last = this.State;
    }

    /// <summary>What was just written, remembered as a step — or as more of the step it carries on from — and said to the document's holder.</summary>
    private void Recorded(ContentChangeKind kind = ContentChangeKind.Written)
    {
        this.Taking(() =>
        {
            this.EditedDocument.Wrote(_last, this.State, this.Parser.Source, kind);
            return true;
        });

        _last = this.State;
    }

    /// <summary>
    /// The caret was put somewhere, or something was picked out, with nothing written: whatever is written next is a step of
    /// its own, and starts from here — so taking it back puts the caret back where the reader had put it.
    /// </summary>
    private void Stayed()
    {
        // Something written and not yet a step — written without being said — is still the step's: the place moving is not a step of its own.
        if (ReferenceEquals(this.State, _last) || !ReferenceEquals(this.Parser.Source, this.EditedDocument.Current)) return;

        _last = this.State;
        this.History.Break();
    }
}
