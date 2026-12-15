using System;
using System.ComponentModel;
using System.IO;
using System.Linq;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// A document being written in: the version it is at, what was written so it can be taken back, and whether that is what was
/// last saved. What a page holds to show content and to hear what became of it — the same object whatever shows it.
///
/// <para>
/// <strong>Nothing here is a control's.</strong> It is a plain object a view-model holds and binds whatever shows the content to,
/// saying what changed through <see cref="Changed"/> and <see cref="INotifyPropertyChanged"/>, which any interface toolkit
/// can listen to. So the document, its history and whether it was saved stay where they are when what draws them does not.
/// </para>
/// <para>
/// <strong>The characters are handed over only when asked.</strong> Writing in it makes <see cref="Current"/> another version
/// and says what changed; nothing builds a string of it to say so. A page learns whether what is shown differs from what was
/// saved (<see cref="IsDirty"/>) and what was just written (<see cref="Changed"/>), and reads the characters when it saves them
/// (<see cref="WriteTo"/>) or has to have them (<see cref="ToString"/>).
/// </para>
/// <para>
/// <strong>Two ways in, one way out.</strong> Whatever shows it writes what the reader does through <see cref="Wrote"/>,
/// <see cref="Undo"/> and <see cref="Redo"/>, since only it knows where the caret was; a page writes through <see cref="Load"/>
/// and <see cref="Write"/>. Either way <see cref="Changed"/> is raised once, with what changed, and whatever shows it takes up a
/// change it did not make.
/// </para>
/// </summary>
public sealed class EditedDocument : INotifyPropertyChanged
{
    private ContentDocument _current;

    /// <summary>The version last saved or loaded: what <see cref="IsDirty"/> holds what is written up against.</summary>
    private ContentDocument _saved;

    private bool _dirty;

    /// <summary>The places held in it, carried through every change before the change is said.</summary>
    private readonly ContentAnchors _anchors = new();

    /// <summary>
    /// Whether what was saved is known only by the history — once the window onto a file it is has moved, what was saved is no one version of
    /// what it holds — rather than also by comparing characters.
    /// </summary>
    private bool _savedByHistory;

    /// <summary>A document holding <paramref name="text"/>, saved as it is.</summary>
    public EditedDocument(string? text = null) : this(ContentDocument.Of(text))
    {
    }

    /// <summary>A document at <paramref name="document"/> — one over a file, say (<see cref="ContentDocument.Of(ContentFile, int, int?)"/>) — saved as it is.</summary>
    public EditedDocument(ContentDocument document)
    {
        _current = _saved = document;
        this.History.Changed += (_, _) => this.Restated();
    }

    /// <summary>The version it is at.</summary>
    public ContentDocument Current => _current;

    /// <summary>What was written, so it can be taken back.</summary>
    public EditHistory History { get; } = new();

    /// <summary>
    /// What shows the document and writes in it — through the source's parser, the one way what it shows is written — which a change the page
    /// writes is handed to (<see cref="Write"/>); null where nothing shows it, and the document takes the change itself.
    /// </summary>
    internal Action<ContentChange, PickedAfter>? WritesThrough { get; set; }

    /// <summary>
    /// Whether what it holds differs from what was last saved or loaded — the characters, not the steps: a change written and then
    /// written back by hand is no change. Asked of the history first, which knows at no cost when every step since was taken back,
    /// then of the lengths, which differ after nearly every keystroke; only an edit that leaves the length as it was compares the
    /// characters.
    /// </summary>
    public bool IsDirty => _dirty;

    /// <summary>Whether there is anything to take back.</summary>
    public bool CanUndo => this.History.CanUndo;

    /// <summary>Whether anything taken back could be written again.</summary>
    public bool CanRedo => this.History.CanRedo;

    /// <summary>Raised once for every version it moves to, with what changed and how it came to.</summary>
    public event EventHandler<ContentSourceChange>? Changed;

    public event PropertyChangedEventHandler? PropertyChanged;

    // ── For the page ────────────────────────────────────────────────────────

    /// <summary>
    /// Shows <paramref name="text"/> in its place, whole: a file opened, a reply that grew. Nothing written before it can be taken
    /// back, and what it holds now is what was saved.
    /// </summary>
    public void Load(string? text) => this.Load(ContentDocument.Of(text));

    /// <summary>Shows <paramref name="document"/> in its place, whole — a file opened over its blocks, say — as <see cref="Load(string?)"/> does.</summary>
    public void Load(ContentDocument document)
    {
        var before = _current;

        _current = _saved = document;
        this.History.Clear();

        // Loaded whole, it stands over no window onto a file — a window loads it and then says it stands over it.
        this.Window = null;

        this.Told(before, _current, new EditState(0), ContentChangeKind.Loaded);
        this.Restated();
    }

    /// <summary>
    /// Takes up <paramref name="more"/> — what another program added to the file it stands over — at its end, or at its start where
    /// <paramref name="atStart"/> says: a log growing as it is read, the head of one read after its tail was shown. Nothing to take back
    /// and nothing to save; whatever shows it carries the caret through it. Growing at the start moves every offset a step was written at,
    /// so the steps are let go; growing at the end moves none. Only a document nothing has been written in grows, since what was added on
    /// disk would otherwise be written over by a save.
    /// </summary>
    public void Grow(ContentDocument more, bool atStart = false)
    {
        if (more.Length == 0) return;
        if (_dirty) throw new InvalidOperationException("a document written in does not grow: saving it would write over what was added on disk");

        var before = _current;
        var after = _current.Apply(new ContentChange([new ContentWrite(atStart ? 0 : _current.Length, 0, more)], 0));

        if (atStart) this.History.Clear();
        else this.History.Restate(_current, after);

        _current = _saved = after;
        this.Told(before, after, new EditState(0), ContentChangeKind.Grown);
    }

    /// <summary>
    /// Holds the same characters as <paramref name="same"/> holds them — over the file they were just saved to, so the file it stood over can
    /// be let go of — with nothing written, nothing moved and nothing that could be taken back lost.
    /// </summary>
    public void Rebase(ContentDocument same)
    {
        var before = _current;
        var restated = _current.Restated(same);

        this.History.Restate(_current, restated);
        if (ReferenceEquals(_saved, _current)) _saved = restated;
        _current = restated;

        this.Told(before, restated, new EditState(0), ContentChangeKind.Rebased);
    }

    /// <summary>The window onto a file too long for one document that this is the document of — or null for a document of its own.</summary>
    public ContentFileWindow? Window { get; internal set; }

    /// <summary>
    /// Brings the step the next undo takes back inside the window onto a file this is the document of, moving the window there where it is
    /// outside it — what whatever takes a step back asks first, so the move is a change it takes up like any other. Nothing, for a document of
    /// its own.
    /// </summary>
    public void ReachUndo()
    {
        if (this.Window is { } window && this.History.UndoSpan is var (start, end)) window.Reach(start, end);
    }

    /// <summary>Brings the step the next redo writes again inside the window onto a file, as <see cref="ReachUndo"/> does for an undo.</summary>
    public void ReachRedo()
    {
        if (this.Window is { } window && this.History.RedoSpan is var (start, end)) window.Reach(start, end);
    }

    /// <summary>
    /// Moves the window onto a file this is the document of <paramref name="by"/> characters through the file, by <paramref name="change"/>:
    /// what leaves it cut away and what comes into it written in. Nothing to take back, nothing lost that could be.
    /// </summary>
    internal void Move(ContentChange change, long by)
    {
        var before = _current;
        var after = _current.Apply(change);

        this.History.Moved(_current, after, by);
        _current = after;
        _savedByHistory = true;

        this.Told(before, after, new EditState(0), ContentChangeKind.Moved);
    }

    /// <summary>
    /// Writes <paramref name="change"/> on the reader's behalf — an edit an assistant made, a block a page put in — as a step of its own that can
    /// be taken back: through whatever shows the document, where anything does, which carries the caret and what is picked out through it.
    /// </summary>
    public void Write(ContentChange change) => this.Writing(change, PickedAfter.Carried);

    /// <summary>
    /// Replaces all of the document with <paramref name="text"/>, as a change to it (<see cref="ContentDocument.ReplacedBy"/>) — a step of its
    /// own that can be taken back, read again as any change is — not as another document, which is read from nothing. The caret and what is
    /// picked out stay where they stood where <paramref name="keepsPicked"/>, as far as the text reaches; otherwise the caret goes to the start
    /// and nothing is picked out.
    /// </summary>
    public void WriteAs(string? text, bool keepsPicked) =>
        this.Writing(_current.ReplacedBy(text), keepsPicked ? PickedAfter.Kept : PickedAfter.Cleared);

    /// <summary>
    /// Writes <paramref name="change"/> as a step of its own: through whatever shows the document, the caret and what is picked out standing as
    /// <paramref name="picked"/> says; with nothing showing it, here.
    /// </summary>
    private void Writing(ContentChange change, PickedAfter picked)
    {
        if (change.Writes.Count == 0) return;

        // Whatever shows the document writes it, through the source's parser.
        if (this.WritesThrough is { } shown)
        {
            shown(change, picked);
            return;
        }

        var before = _current;
        var after = _current.Apply(change);
        if (ReferenceEquals(after, _current)) return;

        var placed = new EditState(Math.Clamp(change.Caret, 0, after.Length));

        this.History.Break();
        this.History.Record(before, new EditState(change.Writes.Min(write => write.Start)), after, placed);
        this.History.Break();

        _current = after;
        this.Told(before, after, placed, ContentChangeKind.Replaced);
    }

    /// <summary>Says that what it holds now has been saved: <see cref="IsDirty"/> is false here and until something else is written.</summary>
    public void MarkSaved()
    {
        _saved = _current;
        _savedByHistory = false;
        this.History.MarkSaved();
        this.Restated();
    }

    /// <summary>Writes what it holds to <paramref name="writer"/> — what saving it is, without a copy of it being made to hand over.</summary>
    public void WriteTo(TextWriter writer) => _current.WriteTo(writer);

    /// <summary>
    /// A place at <paramref name="offset"/> that stays with the characters round it as the document is written in, until it is disposed
    /// (<see cref="ContentAnchor"/>) — in front of what is written exactly there, or after it where <paramref name="leansAfter"/> says.
    /// </summary>
    public ContentAnchor Anchor(int offset, bool leansAfter = false) => _anchors.Add(Math.Clamp(offset, 0, _current.Length), leansAfter);

    /// <summary>What it holds, all of it.</summary>
    public override string ToString() => _current.ToString();

    // ── For whatever shows it ───────────────────────────────────────────────

    /// <summary>
    /// What the reader wrote: the source's parser wrote what it held into <paramref name="written"/>, the reader standing at
    /// <paramref name="before"/> and then <paramref name="after"/> — a step to take back, joining the step being written where it carries on
    /// from it.
    /// </summary>
    public void Wrote(EditState before, EditState after, ContentDocument written, ContentChangeKind kind = ContentChangeKind.Written)
    {
        if (ReferenceEquals(written, _current)) return;

        var was = _current;
        this.History.Record(was, before, written, after);

        _current = written;
        this.Told(was, written, after, kind);
    }

    /// <summary>Where the reader stands with the last step taken back, now what it holds — or null where there is nothing to take back.</summary>
    public EditState? Undo() => this.Stepped(this.History.Undo(_current), ContentChangeKind.Undone);

    /// <summary>Where the reader stands with the last step taken back written again, now what it holds — or null where nothing was taken back.</summary>
    public EditState? Redo() => this.Stepped(this.History.Redo(_current), ContentChangeKind.Redone);

    /// <summary>
    /// The step the next undo takes back, for whatever shows the document to write through the source's parser (<see cref="EditHistory.Undoing"/>)
    /// — then saying what it came to (<see cref="TookStep"/>).
    /// </summary>
    public (ContentChange Change, EditState Place)? Undoing() => this.History.Undoing(_current);

    /// <summary>The step the next redo writes again, as <see cref="Undoing"/> takes one back.</summary>
    public (ContentChange Change, EditState Place)? Redoing() => this.History.Redoing(_current);

    /// <summary>
    /// What shows the document wrote a step taken back or forward: the source's parser wrote what it held into <paramref name="written"/>, which
    /// the history now leaves, the reader standing at <paramref name="placed"/>.
    /// </summary>
    public void TookStep(EditState placed, ContentDocument written, ContentChangeKind kind)
    {
        this.History.Left(written);

        var was = _current;
        _current = written;
        this.Told(was, written, placed, kind);
    }

    private EditState? Stepped((ContentDocument Source, EditState Place)? step, ContentChangeKind kind)
    {
        if (step is not var (source, place)) return null;

        var was = _current;
        _current = source;
        this.Told(was, source, place, kind);

        return place;
    }

    private void Told(ContentDocument before, ContentDocument after, EditState placed, ContentChangeKind kind)
    {
        if (_anchors.Any)
        {
            if (kind == ContentChangeKind.Loaded) _anchors.Clamp(after.Length);
            else _anchors.Carry(Between(before, after));
        }

        this.Restated();
        this.Changed?.Invoke(this, new ContentSourceChange(before, after, placed, kind));
        this.Said(nameof(this.Current));
    }

    /// <summary>
    /// The change that makes <paramref name="after"/> from <paramref name="before"/>: the one either side says (<see cref="ContentDocument.Between"/>),
    /// found by comparing the two only where neither does.
    /// </summary>
    private static ContentChange Between(ContentDocument before, ContentDocument after) =>
        ContentDocument.Between(before, after) ?? after.ChangesFrom(before).Forward;

    /// <summary>What the history now says about taking back and about what was saved, said to whoever is listening where it moved.</summary>
    private void Restated()
    {
        var dirty = !this.History.IsAtSaved && (_savedByHistory || _current.Length != _saved.Length || !_current.Equals(_saved));

        if (dirty != _dirty)
        {
            _dirty = dirty;
            this.Said(nameof(this.IsDirty));
        }

        this.Said(nameof(this.CanUndo));
        this.Said(nameof(this.CanRedo));
    }

    private void Said(string property) => this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
