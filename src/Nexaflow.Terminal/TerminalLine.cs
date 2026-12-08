namespace Nexaflow.Terminal;

/// <summary>
/// One line of a terminal as it stands: its characters and the runs of pens they were written with. Immutable, so a line that has not
/// changed is the same object frame after frame — what draws it shapes it once and keeps that for as long as it is the same line.
/// <para>
/// <see cref="Text"/> runs to the last cell that draws anything — a character, or a background a program painted — so a coloured bar
/// keeps its width; <see cref="Runs"/> cover it end to end. An empty cell reads as a space.
/// </para>
/// </summary>
public sealed class TerminalLine
{
    private static readonly TerminalRun[] NoRuns = [];

    /// <summary>A line with nothing on it.</summary>
    public static TerminalLine Empty { get; } = new(string.Empty, NoRuns);

    private TerminalLine(string text, TerminalRun[] runs)
    {
        Text = text;
        Runs = runs;
    }

    /// <summary>The line's characters, up to the last cell that draws anything.</summary>
    public string Text { get; }

    /// <summary>The line's runs, in order, covering <see cref="Text"/> end to end.</summary>
    public IReadOnlyList<TerminalRun> Runs { get; }

    /// <summary>What the line reads as, its trailing blanks dropped — what is copied, captured and read aloud.</summary>
    public string Words => Text.TrimEnd();

    /// <summary>Whether any run is written with something other than the default pen — a line worth colouring.</summary>
    public bool IsStyled => Runs.Any(run => run.Style != TerminalStyle.Default);

    /// <summary>The line <paramref name="cells"/> hold.</summary>
    public static TerminalLine From(ReadOnlySpan<TerminalCell> cells)
    {
        int length = cells.Length;
        while (length > 0 && cells[length - 1].IsBlank) length--;
        if (length == 0) return Empty;

        var text = new char[length];
        var runs = new List<TerminalRun>();
        int start = 0;
        for (int at = 0; at < length; at++)
        {
            var glyph = cells[at].Glyph;
            text[at] = glyph == '\0' ? ' ' : glyph;
            if (at > 0 && cells[at].Style != cells[at - 1].Style)
            {
                runs.Add(new TerminalRun(start, at - start, cells[start].Style));
                start = at;
            }
        }
        runs.Add(new TerminalRun(start, length - start, cells[start].Style));
        return new TerminalLine(new string(text), [.. runs]);
    }

    /// <summary>A line of <paramref name="text"/> written with one pen — a note the terminal itself writes, not the program.</summary>
    public static TerminalLine Of(string text, TerminalStyle style = default)
    {
        var line = text.ReplaceLineEndings(" ").TrimEnd();
        return line.Length == 0 ? Empty : new TerminalLine(line, [new TerminalRun(0, line.Length, style)]);
    }

    /// <summary>The run the character at <paramref name="column"/> is written in; the default pen past the end of the line.</summary>
    public TerminalStyle StyleAt(int column)
    {
        foreach (var run in Runs)
            if (column >= run.Start && column < run.End) return run.Style;
        return TerminalStyle.Default;
    }

    public override string ToString() => Words;
}
