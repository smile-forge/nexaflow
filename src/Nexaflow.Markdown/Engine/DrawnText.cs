using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Engine.Editing;

namespace Nexaflow.Markdown.Engine;

/// <summary>
/// What content reads as where that is what it draws rather than what was written (<see cref="IContentLanguage.ReadsAsDrawn"/>):
/// the words of its runs of words in the order a reader comes to them, a line between two runs, and every character with the
/// stretch of source it stands for — so a search finds what a reader reads and nothing of the machinery around it, a copy
/// carries the words, and whatever is found is still a place in the source the page can show.
///
/// <para>
/// Read from what the content read to, not from what was laid, so it reaches all of a long document however little of it
/// is on the page. The engine keeps it (<see cref="ContentEngine"/>), and the element washes what is found at the places in
/// the source it stands for, as it washes anything.
/// </para>
/// </summary>
public sealed class DrawnText
{
    private readonly SourcePlace[] _from;

    private DrawnText(string text, SourcePlace[] from)
    {
        Text = text;
        _from = from;
    }

    /// <summary>The page's words, as a reader reads them.</summary>
    public string Text { get; }

    /// <summary>
    /// What <paramref name="tree"/> reads as: the words of every run of words in it (<see cref="Kinds.Words"/>) and of every node that says its own (<see cref="IDrawnWords"/>), in order, a line
    /// between one run and the next, and every character with the stretch of source it stands for. A character written as an
    /// escape — an RTF <c>\'e9</c>, a markdown <c>&amp;eacute;</c> — reads as what it decodes to, standing for the whole escape;
    /// nothing else in a run that is not a word is read.
    /// </summary>
    public static DrawnText Of(ContentNode tree)
    {
        var text = new StringBuilder();
        var from = new List<SourcePlace>();

        Runs(tree, tree.Offset ?? 0, 0, text, from);

        return new DrawnText(text.ToString(), [.. from]);
    }

    /// <summary>
    /// Every run of words <paramref name="node"/> holds, each on a line of its own — <paramref name="node"/> standing at <paramref name="stands"/>, its
    /// offset counted from <paramref name="shift"/>, so every piece is placed through the origins it stands in rather than by its offset alone.
    /// </summary>
    private static void Runs(ContentNode node, int stands, int shift, StringBuilder text, List<SourcePlace> from)
    {
        if (node.IsDerived) return;

        // A node that says its own words — what it draws is not what it holds — says them a line at a time, counted as its own parts count theirs.
        if (node is IDrawnWords drawn)
        {
            var frame = node.IsOrigin ? stands : shift;

            foreach (var line in drawn.Lines)
            {
                Lined(text, from);

                foreach (var (says, place) in line)
                {
                    text.Append(says);
                    for (var letter = 0; letter < says.Length; letter++) from.Add(new SourcePlace(place.Start + frame, place.Length));
                }
            }

            return;
        }

        if (node.Kind == Kinds.Words)
        {
            Lined(text, from);
            Worded(node, stands, shift, text, from);

            return;
        }

        foreach (var (child, start, counted) in node.PartsPlaced(stands, shift)) Runs(child, start, counted, text, from);
    }

    /// <summary>
    /// The words of a run standing at <paramref name="stands"/>, its offset counted from <paramref name="shift"/>: what its words were written as,
    /// and what everything written as other characters stands for.
    /// </summary>
    private static void Worded(ContentNode node, int stands, int shift, StringBuilder text, List<SourcePlace> from)
    {
        if (node.IsDerived) return;

        var at = stands;

        // A piece written as other characters than it reads as — an entity, an escape, punctuation typed plainly, an emoji's
        // name — reads as what it stands for, each character of that standing for the whole of what was written.
        if (MarkdownStandIns.Decoded(node) is { } reads)
        {
            text.Append(reads);
            for (var letter = 0; letter < reads.Length; letter++) from.Add(new SourcePlace(at, node.Width));
            return;
        }

        switch (node.Kind)
        {
            case MarkdownKinds.Word when node.IsLeaf:
                text.Append(node.Text);
                for (var letter = 0; letter < node.Text.Length; letter++) from.Add(new SourcePlace(at + letter, 1));
                return;

            case MarkdownKinds.Encoded:
                if (node.Fact(MarkdownRoles.Decoded)?.Held is not string decoded) return;

                text.Append(decoded);
                for (var letter = 0; letter < decoded.Length; letter++) from.Add(new SourcePlace(at, node.Width));
                return;

            // A tab reads as one, and a line ended where it was asked to be as the end of a line — one that only wraps, as a space.
            case MarkdownKinds.Tab:
            case MarkdownKinds.Break:
                text.Append(node.Kind == MarkdownKinds.Tab ? '\t' : node.Role == MarkdownRoles.Hard ? '\n' : ' ');
                from.Add(new SourcePlace(at, node.Width));
                return;
        }

        foreach (var (child, start, counted) in node.PartsPlaced(stands, shift)) Worded(child, start, counted, text, from);
    }

    /// <summary>A line between what was gathered and what comes next — one, however many things begin there.</summary>
    private static void Lined(StringBuilder text, List<SourcePlace> from)
    {
        if (text.Length == 0 || text[^1] == '\n') return;

        text.Append('\n');
        from.Add(Between);
    }

    /// <summary>
    /// Everywhere <paramref name="occurrences"/> finds something in what is drawn, as the stretch of source it was drawn
    /// for — in the order a reader comes to them, each once.
    /// </summary>
    public IReadOnlyList<(int Start, int Length)> Every(Func<string, IReadOnlyList<(int Index, int Length)>>? occurrences)
    {
        if (occurrences is null || Text.Length == 0) return [];

        var found = new List<(int Start, int Length)>();

        foreach (var (index, length) in occurrences(Text))
        {
            if (length <= 0 || index < 0 || index + length > Text.Length) continue;

            var start = _from[index].Start;
            var end = _from[index + length - 1].End;

            if (found.Count == 0 || found[^1].Start != start) found.Add((start, Math.Max(end - start, 0)));
        }

        return found;
    }

    /// <summary>The words drawn for any of the source from <paramref name="start"/> for <paramref name="length"/>.</summary>
    public string Within(int start, int length)
    {
        var end = start + length;
        var words = new StringBuilder();
        var between = false;

        for (var at = 0; at < Text.Length; at++)
        {
            var from = _from[at];

            // A line between two blocks belongs to neither; it is kept only between two words that are.
            if (from.Start < 0)
            {
                between |= words.Length > 0;

                continue;
            }

            if (from.Start >= end || from.End <= start) continue;

            if (between) words.Append('\n');
            between = false;
            words.Append(Text[at]);
        }

        return words.ToString();
    }

    /// <summary>The line of drawn words holding what was drawn for <paramref name="offset"/> of the source, tidied.</summary>
    public string LineAt(int offset)
    {
        for (var at = 0; at < Text.Length; at++)
        {
            var from = _from[at];
            if (from.Start < 0 || offset < from.Start || offset >= from.End) continue;

            var begins = Text.LastIndexOf('\n', at) + 1;
            var ends = Text.IndexOf('\n', at);

            return Text[begins..(ends < 0 ? Text.Length : ends)].Trim();
        }

        return string.Empty;
    }

    // ── Gathering it ────────────────────────────────────────────────────────

    /// <summary>A line between blocks, which stands for no source at all.</summary>
    private static readonly SourcePlace Between = new(-1, 0);

    /// <summary>
    /// Where the next edge of a word is from <paramref name="offset"/> of the source, in what is drawn — past the spaces on that side, then
    /// past the run of letters, or of punctuation, after them — as the place in the source it falls at; or null where nothing drawn is on
    /// that side before the end of its run of words.
    /// </summary>
    public int? WordEdge(int offset, bool forward)
    {
        // The first character drawn at or after the offset, or the last one drawn before it.
        var at = -1;
        for (var index = 0; index < _from.Length; index++)
        {
            var from = _from[index];
            if (from.Start < 0) continue;

            if (forward ? from.Start >= offset : from.End <= offset) at = index;
            if (forward && at >= 0) break;
        }

        if (at < 0) return null;

        var step = forward ? 1 : -1;
        var stop = at;

        while (Inside(stop) && Text[stop] != '\n' && char.IsWhiteSpace(Text[stop])) stop += step;
        if (!Inside(stop) || Text[stop] == '\n')
            return stop == at ? null : forward ? _from[stop - step].End : _from[stop - step].Start;

        var wordy = Wordy(Text, stop);
        while (Inside(stop) && Text[stop] != '\n' && !char.IsWhiteSpace(Text[stop]) && Wordy(Text, stop) == wordy) stop += step;

        return forward ? _from[stop - step].End : _from[stop - step].Start;

        bool Inside(int index) => index >= 0 && index < Text.Length && _from[index].Start >= 0;

        // A letter written as two halves — a formula's italic letters — is a letter whichever half is asked about.
        static bool Wordy(string text, int at)
        {
            if (char.IsLowSurrogate(text[at]) && at > 0 && char.IsHighSurrogate(text[at - 1])) at--;
            return Rune.TryGetRuneAt(text, at, out var rune) ? Rune.IsLetterOrDigit(rune) || rune.Value == '_' : char.IsLetterOrDigit(text[at]) || text[at] == '_';
        }
    }
}
