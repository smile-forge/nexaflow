using Nexaflow.Markdown.Engine;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// What is written and where the reader stands in it, side by side — for tests asking what an edit comes to without an engine: the source a
/// change is written to (<see cref="Document"/>) and the state it leaves (<see cref="State"/>), which holds only the caret, what is picked
/// out and what is shown as written. Whatever an <see cref="EditState"/> says or makes is asked of <see cref="State"/>, here or through it.
/// </summary>
internal sealed record WrittenState(ContentDocument Document, EditState State)
{
    /// <summary><paramref name="text"/>, the reader standing at <paramref name="caret"/> with <paramref name="selected"/> picked out and <paramref name="raw"/> shown as written.</summary>
    public static WrittenState Of(string text, int caret, IReadOnlyList<EditRange>? selected = null, RawZone? raw = null) =>
        new(ContentDocument.Of(text), new EditState(caret, selected, raw));

    /// <summary><paramref name="text"/>, the caret at its end and nothing picked out.</summary>
    public static WrittenState AtEnd(string text) => Of(text, text.Length);

    public int Caret => this.State.Caret;

    public IReadOnlyList<EditRange>? Selected => this.State.Selected;

    public IReadOnlyList<EditRange> Selection => this.State.Selection;

    public bool HasSelection => this.State.HasSelection;

    public int SelectionStart => this.State.SelectionStart;

    public int SelectionLength => this.State.SelectionLength;

    public RawZone? Raw => this.State.Raw;

    /// <summary>What is picked out, as written — stretches joined in order, a block of columns a line of it a line.</summary>
    public string SelectedText => this.State.Selected is ColumnRanges block
        ? ColumnSelection.Text(this.Document, block)
        : string.Concat(this.State.Selection.Select(range => this.Document.Slice(range.Start, range.Length)));

    /// <summary>What is shown as written, or nothing.</summary>
    public string RawText => this.State.Raw is { } zone && zone.End <= this.Document.Length ? this.Document.Slice(zone.Start, zone.Length) : string.Empty;

    public WrittenState MoveCaretTo(int offset) => this with { State = this.State.MoveCaretTo(Math.Min(offset, this.Document.Length)) };

    public WrittenState Select(int start, int length) => this with { State = this.State.Select(start, length) };

    public WrittenState Select(IReadOnlyList<EditRange> ranges) => this with { State = this.State.Select(ranges) };

    public WrittenState Settled() => this with { State = this.State.Settled() };

    /// <summary>What <paramref name="change"/> leaves this in: written to <see cref="Document"/>, or for a change writing nothing, only placed.</summary>
    public WrittenState OnceWritten(ContentChange change)
    {
        if (change.Writes.Count == 0) return this with { State = this.State.Placing(change) };

        var document = this.Document.Apply(change);
        return new WrittenState(document, new EditState(Math.Clamp(change.Caret, 0, document.Length), change.Chooses ?? change.PicksOut ?? (IReadOnlyList<EditRange>)[], change.Raw));
    }

    /// <summary>What the change <paramref name="edit"/> makes of <see cref="State"/> leaves this in.</summary>
    public WrittenState OnceWritten(Func<EditState, ContentChange> edit) => this.OnceWritten(edit(this.State));
    /// <summary>
    /// What <paramref name="change"/> leaves this in, written by a root parser of <paramref name="language"/> over <see cref="Document"/>, as the
    /// engine writes every change — words as the reader means them spelled as the language where they land spells them — or null where the
    /// language refuses to write them.
    /// </summary>
    public WrittenState? OnceRewritten(ContentChange change, ContentLanguage language)
    {
        if (change.Writes.Count == 0) return this with { State = this.State.Placing(change) };

        var reading = new SourceReading(language, language.Name ?? string.Empty, int.MaxValue, int.MaxValue);
        var parser = language.Source?.Invoke(this.Document, reading) ?? new SourceParser(this.Document, reading);

        return parser.Rewrite(change, this.State.Caret) is { } rewrite ? new WrittenState(rewrite.Source, ContentEngine.StateAfter(change, rewrite)) : null;
    }}
