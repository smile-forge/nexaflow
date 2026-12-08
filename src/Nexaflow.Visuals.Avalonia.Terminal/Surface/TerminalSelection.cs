using Nexaflow.Terminal;

namespace Nexaflow.Visuals.Avalonia.Terminal;

/// <summary>What a press picks out as it is dragged: characters, whole words (a double press) or whole lines (a triple one).</summary>
internal enum TerminalSelectionUnit
{
    Character,
    Word,
    Line,
}

/// <summary>
/// What is picked out of a terminal: from where the press began (<see cref="Anchor"/>) to where the pointer is (<see cref="Active"/>), by
/// <see cref="Unit"/>. Places are line numbers and columns, never indexes, so it stays on the words it was made on as output scrolls them
/// up and the oldest lines are let go.
/// </summary>
internal readonly record struct TerminalSelection(TerminalPoint Anchor, TerminalPoint Active, TerminalSelectionUnit Unit)
{
    // What ends a word besides blanks: what surrounds a path or an argument rather than belonging to it.
    private const string Delimiters = "\"'`()[]{}<>|,;│";

    /// <summary>The stretch picked out in <paramref name="display"/>: its start, and its end — exclusive — grown to whole words or lines.</summary>
    public (TerminalPoint Start, TerminalPoint End) Span(TerminalDisplay display)
    {
        var (from, to) = Anchor <= Active ? (Anchor, Active) : (Active, Anchor);
        switch (Unit)
        {
            case TerminalSelectionUnit.Word:
                return (new TerminalPoint(from.Line, WordAt(display, from).Start), new TerminalPoint(to.Line, WordAt(display, to).End));
            case TerminalSelectionUnit.Line:
                return (new TerminalPoint(from.Line, 0), new TerminalPoint(to.Line, int.MaxValue));
            default:
                return (from, to);
        }
    }

    /// <summary>Whether nothing is picked out.</summary>
    public bool IsEmpty(TerminalDisplay display) => Span(display) is var (start, end) && start == end;

    /// <summary>Whether the cell at <paramref name="line"/>, <paramref name="column"/> is picked out.</summary>
    public static bool Covers((TerminalPoint Start, TerminalPoint End) span, long line, int column)
    {
        var at = new TerminalPoint(line, column);
        return at >= span.Start && at < span.End;
    }

    /// <summary>The word the cell at <paramref name="at"/> is in, start to end (exclusive); the cell alone when it is a blank or a
    /// delimiter.</summary>
    public static (int Start, int End) WordAt(TerminalDisplay display, TerminalPoint at)
    {
        var text = display.LineNumbered(at.Line)?.Text ?? string.Empty;
        if (at.Column >= text.Length || !InWord(text[at.Column])) return (at.Column, at.Column + 1);

        int start = at.Column, end = at.Column + 1;
        while (start > 0 && InWord(text[start - 1])) start--;
        while (end < text.Length && InWord(text[end])) end++;
        return (start, end);
    }

    private static bool InWord(char ch) => !char.IsWhiteSpace(ch) && Delimiters.IndexOf(ch) < 0;
}
