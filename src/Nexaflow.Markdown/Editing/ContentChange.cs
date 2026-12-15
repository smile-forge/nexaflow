using System;
using System.Collections.Generic;
using System.Linq;
using Nexaflow.Markdown.Ast;

namespace Nexaflow.Markdown.Editing;

/// <summary>
/// One stretch of the document written over, named in the document as it stood before the edit — by the node of the syntax tree
/// whose characters are given a new value, or by where it starts and how long it is where no node stands for it (text typed at a
/// caret).
///
/// <para>
/// What is written is a string, or — for a long stretch kept to be written back, what an edit wrote over and taking it back writes
/// again — a stretch of a document sharing the leaves it stands in (<see cref="Held"/>), so writing a gigabyte over costs the paths
/// cut to it, not a string of it. Its length is known either way (<see cref="WrittenLength"/>); its characters are read only when
/// <see cref="Text"/> is asked for.
/// </para>
/// </summary>
public readonly record struct ContentWrite
{
    private readonly string? _text;

    /// <summary><paramref name="Text"/> written over the stretch from <paramref name="Start"/> over <paramref name="Length"/> characters.</summary>
    public ContentWrite(int Start, int Length, string Text)
    {
        this.Start = Start;
        this.Length = Length;
        _text = Text;
    }

    /// <summary>The characters of <paramref name="held"/> written over the stretch from <paramref name="start"/> over <paramref name="length"/>, shared rather than copied.</summary>
    public ContentWrite(int start, int length, ContentDocument held)
    {
        this.Start = start;
        this.Length = length;
        this.Held = held;
    }

    /// <summary><paramref name="part"/>'s characters given <paramref name="value"/> in their place.</summary>
    public ContentWrite(ContentPart part, string value) : this(part.Start, part.Length, value) => this.Part = part;

    /// <summary>
    /// <paramref name="words"/> written in <paramref name="part"/>, from <paramref name="start"/> over <paramref name="length"/>
    /// characters, as the reader means them rather than as the source has to hold them: the engine has the language's parser make
    /// them safe for the part before they are written, and writes nothing where they cannot be.
    /// </summary>
    public static ContentWrite Words(ContentPart part, int start, int length, string words) =>
        new(start, length, words) { Part = part, Meant = true };

    /// <summary>Where the stretch starts.</summary>
    public int Start { get; init; }

    /// <summary>How long it is: none, for text written between two characters.</summary>
    public int Length { get; init; }

    /// <summary>What is written in its place — read out of <see cref="Held"/> where that holds it, which costs what it holds.</summary>
    public string Text
    {
        get => _text ?? this.Held?.ToString() ?? string.Empty;
        init
        {
            _text = value;
            this.Held = null;
        }
    }

    /// <summary>What is written in its place where it is a stretch of a document sharing that document's leaves, rather than a string — or null.</summary>
    public ContentDocument? Held { get; private init; }

    /// <summary>How many characters are written in its place, known without reading them.</summary>
    public int WrittenLength => _text?.Length ?? this.Held?.Length ?? 0;

    /// <summary>The node whose characters are written over, where the edit named one.</summary>
    public ContentPart? Part { get; init; }

    /// <summary>Whether <see cref="Text"/> is words as the reader means them, still to be made safe for <see cref="Part"/>.</summary>
    public bool Meant { get; init; }

    /// <summary>Where the stretch ends.</summary>
    public int End => this.Start + this.Length;

    /// <summary>The same stretch and what is written over it, without the node it named or whether it was meant: what a version keeps of it.</summary>
    public ContentWrite Bare() => this.Held is { } held ? new ContentWrite(this.Start, this.Length, held) : new ContentWrite(this.Start, this.Length, this.Text);

    public void Deconstruct(out int Start, out int Length, out string Text) => (Start, Length, Text) = (this.Start, this.Length, this.Text);
}

/// <summary>
/// What an edit is to be, as the language it landed in says: every stretch written over and what goes there, and where the
/// caret and whatever is shown as written stand once it is made. The engine makes it and lays the content out again; a language
/// only says what it is.
/// </summary>
/// <param name="Writes">The stretches written over, in the document as it stood, none overlapping another — none at all for an edit that only takes the key, or only shows something as written.</param>
/// <param name="Caret">Where the caret goes, in the document as it reads afterwards.</param>
/// <param name="Raw">What is shown as written afterwards, in those offsets too — or null for nothing.</param>
public sealed record ContentChange(IReadOnlyList<ContentWrite> Writes, int Caret, RawZone? Raw = null)
{
    /// <summary>The key taken and nothing changed: what a key means where there is nothing here for it to do.</summary>
    /// <summary>
    /// What the change leaves picked out as whole things drawn — a box the reader has finished writing in — rather than a caret to
    /// write at; or null, where it leaves the caret.
    /// </summary>
    public WholeRanges? Chooses { get; init; }

    /// <summary>
    /// What the change leaves picked out as stretches of text, in the document it makes — lines indented and still picked out, so the key
    /// can be pressed again — or null, where it leaves the caret, or what <see cref="Chooses"/> says.
    /// </summary>
    public IReadOnlyList<EditRange>? PicksOut { get; init; }

    public static ContentChange Stay(EditState state) => new([], state.Caret, state.Raw);

    /// <summary>
    /// Nothing of the language's own: what the engine does for <paramref name="kind"/> anyway, wherever the reader asked for
    /// it. A diagram offers Paste over a label because a label takes words, and what a paste comes to is the engine's — so it
    /// says which edit it means rather than spelling out an edit it would only get wrong.
    /// </summary>
    public static ContentChange Asks(EditKind kind) => new([], 0) { Asked = kind };

    /// <summary>The edit the language asked the engine to make of its own, where it asked for one instead of saying what to write.</summary>
    public EditKind? Asked { get; init; }

    /// <summary>Nothing written, and <paramref name="shown"/> put in front of the reader as the characters it was written with.</summary>
    public static ContentChange Showing(EditState state, RawZone? shown) => new([], state.Caret, shown);

    /// <summary><paramref name="text"/> written over one stretch, and the caret after it unless <paramref name="caret"/> says otherwise.</summary>
    public static ContentChange Write(int start, int length, string text, int? caret = null, RawZone? raw = null) =>
        // Writing nothing over nothing is no write — a character a place cannot hold, dropped — so the caret is placed and the source left as it is.
        length == 0 && text.Length == 0
            ? new([], caret ?? start, raw)
            : new([new ContentWrite(start, length, text)], caret ?? start + text.Length, raw);

    /// <summary>
    /// <paramref name="text"/> written as typing writes it: over whatever is picked out, or at the caret, and the caret after it.
    /// What is shown as written is <paramref name="shown"/> where that is said; otherwise it stays over the characters it was over,
    /// and is gone with what was picked out.
    /// </summary>
    public static ContentChange Typed(EditState state, string text, RawZone? shown = null)
    {
        if (state.HasSelection)
        {
            var from = state.Selection[0].Start;
            return new([.. state.Selection.Select((range, at) => new ContentWrite(range.Start, range.Length, at == 0 ? text : string.Empty))],
                       from + text.Length, shown);
        }

        var caret = Math.Max(0, state.Caret);
        return new([new ContentWrite(caret, 0, text)], caret + text.Length, shown ?? Moved(state.Raw, caret, text.Length));

        // What is shown as written stays over the same characters: pushed along by what is written in front of it, and grown by
        // what is written inside it.
        static RawZone? Moved(RawZone? zone, int at, int by) => zone switch
        {
            null => null,
            { } z when at <= z.Start => z with { Start = z.Start + by, End = z.End + by },
            { } z when at < z.End => z with { End = z.End + by },
            var z => z,
        };
    }

    /// <summary>The same, and <paramref name="write"/> as well — the caret and what is shown as written as they were said.</summary>
    public ContentChange And(ContentWrite write) => this with { Writes = [.. this.Writes, write] };

    /// <summary>
    /// Whether <paramref name="other"/> writes exactly what this writes, exactly where — the same edit, however each was arrived at.
    /// What two drops at neighbouring points ask the same question by: a drop that writes what the last one wrote need not be laid
    /// out again.
    /// </summary>
    public bool WritesAlike(ContentChange? other) =>
        other is not null && this.Writes.Count == other.Writes.Count
        && this.Writes.Zip(other.Writes).All(pair => pair.First.Start == pair.Second.Start && pair.First.Length == pair.Second.Length
                                                     && string.Equals(pair.First.Text, pair.Second.Text, StringComparison.Ordinal));

    /// <summary>
    /// Where <paramref name="offset"/>, a place in the document as it stood, stands once this change is written round it: moved along by
    /// what is written in front of it, and — for a place inside a stretch written over — at the start of what took its place, or at its end
    /// where <paramref name="leansAfter"/> says. What is written exactly at the place goes in front of it only where it leans after.
    /// The one rule every place carried through an edit moves by: a caret, an anchor, what is picked out.
    /// </summary>
    public int Carried(int offset, bool leansAfter = false)
    {
        var moved = offset;

        foreach (var write in this.Writes.OrderBy(write => write.Start))
        {
            if (write.End < offset || (write.End == offset && (write.Length > 0 || leansAfter))) moved += write.WrittenLength - write.Length;
            else if (write.Start < offset) return Math.Max(0, write.Start + (moved - offset)) + (leansAfter ? write.WrittenLength : 0);
            else break;
        }

        return moved;
    }
}

/// <summary>
/// Stretches picked out as whole things drawn — a box, a slice — rather than characters dragged over: nothing in them is being written
/// in, so no caret stands there. What a change that ends the writing leaves picked out (<see cref="ContentChange.Chooses"/>), carried
/// as the selection it makes so whatever shows it knows it was chosen whole.
/// </summary>
public sealed class WholeRanges(IList<EditRange> ranges) : System.Collections.ObjectModel.ReadOnlyCollection<EditRange>(ranges);
