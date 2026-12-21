using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

using Nexaflow.Icons;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Prose;

using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Localization;

namespace Nexaflow.Markdown.Engine.Prose;

/// <summary>
/// What an edit means in markdown's own source: the document, wherever it is not another language.
///
/// <para>
/// <strong>What is typed is what is on the page.</strong> The document is written in as a word processor is, and
/// markdown is how it is kept. A reader who types an asterisk means an asterisk, so one typed where markdown would read
/// it as markup is written behind a backslash — the page shows what was typed, and the source still says it. Nothing
/// typed ever turns into formatting.
/// </para>
/// <para>
/// Only a character typed is the reader's own. Text arriving whole — a paste, a palette key, a drop — is markdown
/// already, and is written as it came.
/// </para>
/// <para>
/// <strong>Enter starts what comes next.</strong> In a list it is the next item, marked as this one was; in a quote, the
/// next paragraph of the quote; anywhere else, the next paragraph. An item with nothing written in it ends the list
/// instead, which is Enter pressed twice. A table's cell is one line, so Enter there does nothing.
/// </para>
/// <para>
/// <strong>Backspace at the end of a line shows the line as it was written.</strong> There is machinery on that line
/// that is not on the screen — the hashes of a heading, the marks round a word set heavy, an item's marker — and a key
/// that takes back a character has nothing to take where the character it would take is not drawn. So it shows the
/// characters instead, which is the one thing a reader wanting to change the markup is reaching for. Moving away puts
/// it back. At the start of a paragraph it takes back the gap before it, joining the two.
/// </para>
/// <para>
/// <strong>A right-click offers a block in any language there is one to start in.</strong> Each is drawn as its icon, dropped down
/// from the ribbon's one Insert button, and choosing one writes the block it starts from after the block the ribbon was opened over.
/// </para>
/// </summary>
internal sealed partial class MarkdownEdits : IContentLanguage, IOnEdit
{
    public static MarkdownEdits Instance { get; } = new();

    /// <inheritdoc/>
    public ContentChange? Edit(ContentEdit edit) => edit.Kind switch
    {
        EditKind.Typing => Typing(edit),
        EditKind.Settling when edit.Text == "\n" => Breaking(edit),
        EditKind.Settling => Typing(edit),
        EditKind.Erasing => Erasing(edit, forward: false),
        EditKind.Deleting => Erasing(edit, forward: true),
        EditKind.Emboldening => Wrapped(edit.State, "**"),
        EditKind.Emphasising => Wrapped(edit.State, "*"),
        _ => null,
    };

    /// <summary>
    /// Each stretch picked out between a pair of <paramref name="mark"/>s — strong for <c>**</c>, emphasised for <c>*</c> — the caret inside
    /// the last pair; or, with nothing picked out, an empty pair at the caret with the caret between them, ready to be written in.
    /// </summary>
    private static ContentChange Wrapped(EditState state, string mark)
    {
        if (!state.HasSelection)
        {
            return new ContentChange([new ContentWrite(state.Caret, 0, mark + mark)], state.Caret + mark.Length);
        }

        var writes = state.Selection.SelectMany(range => (ContentWrite[])[new(range.Start, 0, mark), new(range.End, 0, mark)]).ToList();
        var caret = state.Selection[^1].End + ((state.Selection.Count - 1) * 2 * mark.Length) + mark.Length;

        return new ContentChange(writes, caret);
    }

    /// <inheritdoc/>
    public IOnEdit OnEdit => this;

    /// <summary>Prose is chosen by the letter: a drag from one word to another starts and ends where it was pointed, across lines, marks and formulas alike.</summary>
    public bool ChosenByLetter => true;

    /// <summary>
    /// A block to start in every language there is one to start in (<see cref="ContentLanguages.Insertable"/>), each drawn as its icon and
    /// named for a reader hovering over it, behind the one button they are browsed from — nothing, where the reader may not write.
    /// </summary>
    public IReadOnlyList<MiniRibbonControl> Ribbon(ContentAsk ask) => ask.IsReadOnly ? [] :
    [
        new MiniRibbonChoice(Inserts, Str.Get("Markdown.Ribbon.Insert"),
                             [.. ContentLanguages.Insertable.Where(language => language.Name is not null).Select(language => new MiniRibbonOption(language.Name!, language.DisplayName?.Invoke() ?? language.Name!)
                             {
                                 Shape = RibbonMarks.Drawn(ask.Medium, ask.Style, language.Icon),
                             })],
                             Started),
    ];

    /// <summary>
    /// What a block's corner offers. A heading of the document's own offers to fold its section away, where the section holds
    /// anything and the heading has a name the folding is kept by; any other heading offers nothing, since prose is read rather
    /// than handled. Anything else asked of markdown — a block of it written inside other content — is the usual.
    /// </summary>
    public BlockCorner Corner(ContentAsk ask)
    {
        if (ask.Part is not { Kind: MarkdownKinds.Heading }) return BlockCorner.Usual;

        return ask.Section is { Holds: true } section
            ? BlockCorner.None with { Adds = [new LayoutIntent(LayoutVerbs.Collapse, section.Name, "Fold this section")] }
            : BlockCorner.None;
    }

    /// <summary>What the choice of a block to start is known by on the ribbon.</summary>
    private const string Inserts = "insert";

    /// <summary>
    /// A block started in the language chosen: the block it starts from, written after the block the ribbon was opened over with a blank
    /// line either side, and the caret at the end of its last line, where a reader goes on to write it.
    /// </summary>
    private static ContentChange? Started(ContentEdit edit, MiniRibbonOption language)
    {
        if (ContentLanguages.Insertable.FirstOrDefault(insertable => insertable.Name == language.Id)?.DefaultBlock is not { } starts) return null;

        var block = starts.ReplaceLineEndings("\n");
        var root = edit.Root;
        var end = Outermost(edit) is { } over ? over.Start + over.Length : edit.State.Caret;

        // At the end of the line the block over ends on, so the gap after it stays after the new one.
        var at = root.PrintedLineAround(Math.Clamp(end - 1, edit.Start, edit.End)).End;

        var lead = at == edit.Start ? string.Empty : "\n\n";
        var ahead = root.PrintedBetween(at, Math.Min(edit.End, at + 2));
        var trail = ahead.Length == 0 ? "\n" : (ahead == "\n" && at + 1 == edit.End) || ahead == "\n\n" ? string.Empty : "\n";

        return ContentChange.Write(at, 0, lead + block + trail, caret: at + lead.Length + block.LastIndexOf("\n```", StringComparison.Ordinal));
    }

    /// <summary>The block of the document the edit landed in — the part it names, or what holds it, just under the root — or null for none.</summary>
    private static ContentPart? Outermost(ContentEdit edit)
    {
        for (var part = edit.Part; part?.Parent is { } parent; part = parent)
            if (ReferenceEquals(parent, edit.Root)) return part;

        return null;
    }

    /// <summary>
    /// A character written so it reads as itself. A line shown as its characters stays shown as its characters while it is written
    /// in — typed at its end it grows to hold what was typed, or the markup would turn back into what it reads as under the caret.
    /// </summary>
    private static ContentChange? Typing(ContentEdit edit)
    {
        var state = edit.State;
        var text = edit.Text;
        if (text.Length == 0) return null;

        if (!state.HasSelection && state.Raw is { } shown && shown.Holds(state.Caret))
            return ContentChange.Typed(state, text, shown with { End = shown.End + text.Length });

        return text.Length == 1 && Prose(edit.Part) ? Literal(edit, text[0]) : null;
    }

    /// <summary>Enter: what comes next after the line it was pressed on.</summary>
    private static ContentChange? Breaking(ContentEdit edit)
    {
        var state = edit.State;
        if (!state.HasSelection && state.Raw is { } shown && shown.Holds(state.Caret)) return null;
        if (!Prose(edit.Part)) return null;

        // A table is a line per row, so there is no second line a cell could go on to.
        if (Within(edit.Part, MarkdownKinds.Cell)) return ContentChange.Stay(state);

        return Broken(edit, Within(edit.Part, MarkdownKinds.Item));
    }

    /// <summary>Taking back a character: the gap between two paragraphs, or the characters a line was written with.</summary>
    private static ContentChange? Erasing(ContentEdit edit, bool forward)
    {
        var state = edit.State;
        if (state.HasSelection) return null;

        // Already shown as its characters: it is text to its ends, and no further.
        if (state.Raw is { } raw)
            return !forward && raw.Holds(state.Caret) && state.Caret == raw.Start ? ContentChange.Stay(state) : null;

        if (Joined(edit, forward) is { } joined) return joined;
        if (forward) return null;

        return Written(edit) is { } line ? ContentChange.Showing(state, line) : null;
    }

    // ── What is typed is what is on the page ────────────────────────────────

    /// <summary>
    /// The character written so that it reads as itself — behind a backslash where markdown would read it as markup, and
    /// as itself everywhere else. Null where nothing needs doing, which leaves it to be typed as any character is.
    /// </summary>
    internal static ContentChange? Literal(ContentEdit edit, char typed)
    {
        // Everything asked here is about the line so far, which taking out what is picked out leaves as it stands: the line the character goes on,
        // up to where it goes — read from the tree.
        var state = edit.State;
        var caret = state.HasSelection ? state.SelectionStart : state.Caret;
        var (line, source) = Read(edit.Root, caret, caret);
        var at = source.Length;

        // Two things only become markup once something follows them, so they are put beyond it when that arrives: an
        // entity when its semicolon is typed, and a tag when the first letter of its name is.
        var behind = typed == ';' ? Entity(source, at)
                   : (char.IsLetter(typed) || typed is '/' or '!' or '?') && at > 0 && source[at - 1] == '<' && !Escaped(source, at - 1) ? at - 1
                   : (int?)null;

        if (behind is { } mark)
        {
            var written = ContentChange.Typed(state, typed.ToString());
            return written.And(new ContentWrite(line + mark, 0, "\\")) with { Caret = written.Caret + 1, Raw = null };
        }

        return Marks(source, at, typed) ? ContentChange.Typed(state, "\\" + typed) : null;
    }

    /// <summary>Whether <paramref name="typed"/>, written at <paramref name="at"/>, is something markdown would read as markup.</summary>
    private static bool Marks(string source, int at, char typed)
    {
        var before = at > 0 ? source[at - 1] : '\n';
        var starts = Starts(source, at);

        return typed switch
        {
            '\\' or '`' or '*' or '[' or ']' or '~' or '|' or '$' or '^' => true,

            // Inside a word an underscore opens nothing, which is what lets snake_case be written as it is.
            '_' => !char.IsLetterOrDigit(before),

            // Doubled they mark a word; at the start of a line they underline the one above it into a heading.
            '=' or '+' => before == typed || starts,

            '#' or '>' or '-' or ':' => starts,

            // A number and a full stop at the start of a line is a list.
            '.' or ')' => Counted(source, at),

            _ => false,
        };
    }

    /// <summary>
    /// Whether what stands before <paramref name="at"/> on its line is only the machinery of the blocks it is in — a
    /// quote's marks, an item's marker, a heading's hashes — so that anything typed there begins what the line says.
    /// </summary>
    private static bool Starts(string source, int at) => Opening().IsMatch(Before(source, at));

    /// <summary>Whether the line so far, past its machinery, is a number — so a full stop or a bracket after it would count.</summary>
    private static bool Counted(string source, int at)
    {
        var line = Before(source, at);
        var opening = Opening().Match(line);
        var rest = line[(opening.Success ? opening.Length : 0)..];

        return rest.Length is > 0 and <= 9 && rest.All(char.IsAsciiDigit);
    }

    /// <summary>The line <paramref name="at"/> is on, up to it.</summary>
    private static string Before(string source, int at)
    {
        var start = at == 0 ? 0 : source.LastIndexOf('\n', at - 1) + 1;
        return source[start..at];
    }

    /// <summary>Where an unescaped <c>&amp;</c> starts what the semicolon about to be typed would make an entity, or null.</summary>
    private static int? Entity(string source, int at)
    {
        var from = at - 1;
        while (from >= 0 && (char.IsAsciiLetterOrDigit(source[from]) || source[from] == '#')) from--;

        return from >= 0 && from < at - 1 && source[from] == '&' && !Escaped(source, from) ? from : null;
    }

    /// <summary>Whether the character at <paramref name="at"/> is already written behind a backslash.</summary>
    private static bool Escaped(string source, int at)
    {
        var slashes = 0;
        for (var before = at - 1; before >= 0 && source[before] == '\\'; before--) slashes++;
        return slashes % 2 == 1;
    }

    // ── Enter starts what comes next ────────────────────────────────────────

    /// <summary>
    /// What Enter writes where the caret is: the next item, the next paragraph of a quote, or the next paragraph — over whatever is
    /// picked out.
    /// </summary>
    private static ContentChange Broken(ContentEdit edit, bool inItem)
    {
        var state = edit.State;
        var at = state.HasSelection ? state.SelectionStart : state.Caret;
        var (start, line) = Cleared(edit);
        var end = start + line.Length;

        var quote = Quoted().Match(line).Value;

        if (inItem && Marker().Match(line, quote.Length) is { Success: true } marker && marker.Index == quote.Length)
        {
            var written = start + quote.Length + marker.Length;

            // Nothing written in it: this is the Enter that ends the list. The item becomes the blank line that ends it, and the caret goes on
            // the line after, so what is written next is a paragraph of its own rather than more of the item above.
            if (!state.HasSelection && string.IsNullOrWhiteSpace(line[(Math.Min(written, end) - start)..]) && at >= written)
                return ContentChange.Write(start, end - start, quote.TrimEnd() + "\n" + quote);

            var bullet = marker.Groups["bullet"].Value;
            var next = int.TryParse(bullet[..^1], out var number) && bullet.Length > 1 && bullet[^1] is '.' or ')'
                ? (number + 1).ToString() + bullet[^1]
                : bullet;

            return ContentChange.Typed(state, "\n" + quote + marker.Groups["indent"].Value + next + marker.Groups["gap"].Value
                                              + (marker.Groups["task"].Success ? "[ ] " : string.Empty));
        }

        return ContentChange.Typed(state, quote.Length > 0 ? "\n" + quote.TrimEnd() + "\n" + quote : "\n\n");
    }

    /// <summary>
    /// The line the caret is on as it will stand once what is picked out is gone — where it starts, and what it holds — read from the tree,
    /// never written: what stands between the stretches picked out, from the start of the first one's line to the end of the last one's.
    /// </summary>
    private static (int Start, string Line) Cleared(ContentEdit edit)
    {
        var (state, root) = (edit.State, edit.Root);
        if (!state.HasSelection) return Read(root, state.Caret, null);

        var (start, _) = Read(root, state.SelectionStart, state.SelectionStart);
        var kept = new System.Text.StringBuilder();
        var from = start;

        foreach (var range in state.Selection)
        {
            kept.Append(root.PrintedBetween(from, range.Start));
            from = range.End;
        }

        var end = Bounded(root, from) ? root.PrintedLineAround(from).End : from;
        return (start, kept.Append(root.PrintedBetween(from, Math.Max(from, end))).ToString());
    }

    /// <summary>
    /// The line holding <paramref name="at"/> in the tree under <paramref name="root"/> — where it starts, and what it holds up to
    /// <paramref name="upTo"/>, or to its end where that is null. Nothing, where the tree does not reach so far.
    /// </summary>
    private static (int Start, string Line) Read(ContentPart root, int at, int? upTo)
    {
        if (!Bounded(root, at)) return (at, string.Empty);

        var (start, end) = root.PrintedLineAround(at);
        return (start, root.PrintedBetween(start, Math.Clamp(upTo ?? end, start, end)));
    }

    /// <summary>Whether <paramref name="at"/> stands within what <paramref name="root"/> was read from.</summary>
    private static bool Bounded(ContentPart root, int at) => at >= root.Start && at <= root.End;

    // ── Backspace ───────────────────────────────────────────────────────────

    /// <summary>
    /// Backspace at the start of a paragraph, or delete at the end of one, where only the gap between it and its neighbour
    /// is in the way: the gap goes, and the two are one. Null anywhere else.
    /// </summary>
    private static ContentChange? Joined(ContentEdit edit, bool forward)
    {
        var root = edit.Root;
        var at = edit.State.Caret;
        if (!Bounded(root, at)) return null;

        var (from, to) = forward ? (at, Skip(root, at, +1)) : (Skip(root, at, -1), at);
        if (to - from < 2 || root.PrintedBetween(from, to).Count(character => character == '\n') < 2) return null;

        // Nothing on the far side of the gap is no neighbour to join.
        if (from == root.Start || to == root.End) return null;

        return ContentChange.Write(from, to - from, string.Empty);
    }

    /// <summary>Past the white space on one side of <paramref name="at"/>, read from the tree a character at a time.</summary>
    private static int Skip(ContentPart root, int at, int step)
    {
        var to = at;
        if (step < 0) while (to > root.Start && char.IsWhiteSpace(root.PrintedBetween(to - 1, to)[0])) to--;
        else while (to < root.End && char.IsWhiteSpace(root.PrintedBetween(to, to + 1)[0])) to++;
        return to;
    }

    /// <summary>
    /// The line the caret stands at the end of, where that line is drawn as something other than the characters it was
    /// written with — or null where it is drawn as itself, and taking back a character means taking back a character.
    /// </summary>
    private static RawZone? Written(ContentEdit edit)
    {
        var caret = edit.State.Caret;
        if (!Bounded(edit.Root, caret)) return null;

        var (start, end) = edit.Root.PrintedLineAround(caret);
        if (caret != end || start >= end) return null;

        return Shows(edit.Landing, start, end) ? null : new RawZone(start, end);
    }

    /// <summary>
    /// Whether every character of a line is on the screen as itself. Asked of what was drawn rather than of the tree,
    /// because the question is what a reader can see: a run says whether what it shows is what it was set from, and a
    /// line whose runs do not account for all of it has something on it that is not being shown.
    /// </summary>
    private static bool Shows(Landing landing, int start, int end)
    {
        var shown = 0;

        foreach (var piece in landing.Laid.Root.SelfAndDescendants())
            if (piece.Words is { Maps: true }
                && piece.Part is { } part
                && part.Start >= start
                && part.Start + part.Length <= end)
                shown += part.Length;

        return shown >= end - start;
    }

    // ── Where the caret is ──────────────────────────────────────────────────

    private static bool Prose(ContentPart? part) =>
        part is null || (!Within(part, MarkdownKinds.Code, MarkdownKinds.Html, MarkdownKinds.FrontMatter, MarkdownKinds.Reference, MarkdownKinds.Formula)
                         && !ContentNested.Holders(part).Any());

    /// <summary>Whether a part is, or is inside, one of <paramref name="kinds"/>.</summary>
    private static bool Within(ContentPart? part, params string[] kinds)
    {
        for (var at = part; at is not null; at = at.Parent)
            if (kinds.Contains(at.Kind)) return true;

        return false;
    }

    /// <summary>The machinery a line opens with: a quote's marks, an item's marker and its box, a heading's hashes.</summary>
    [GeneratedRegex(@"^[ \t>]*(?:(?:[-*+]|\d{1,9}[.)])[ \t]+(?:\[[ xX]\][ \t]+)?)*(?:#{1,6}[ \t]+)?[ \t]*$")]
    private static partial Regex Opening();

    /// <summary>A quote's marks at the start of a line.</summary>
    [GeneratedRegex(@"^(?:[ \t]{0,3}>[ \t]?)*")]
    private static partial Regex Quoted();

    /// <summary>An item's marker: how far in it is, the bullet or number, the gap after it, and its box.</summary>
    [GeneratedRegex(@"\G(?<indent>[ \t]*)(?<bullet>[-*+]|\d{1,9}[.)])(?<gap>[ \t]+)(?<task>\[[ xX]\][ \t]+)?")]
    private static partial Regex Marker();
}
