namespace Nexaflow.Terminal;

/// <summary>How a program has asked the terminal to send it input — what the keyboard and a paste turn into.</summary>
[Flags]
public enum TerminalModes
{
    None = 0,

    /// <summary>The arrow keys, Home and End send their application form (<c>ESC O A</c>, DECCKM <c>?1</c>) — vi, less and the
    /// readline of a shell ask for it.</summary>
    ApplicationCursorKeys = 1 << 0,

    /// <summary>A paste is sent between <c>ESC [200~</c> and <c>ESC [201~</c> (<c>?2004</c>), so the program takes it as pasted text and
    /// never runs a line of it on its own.</summary>
    BracketedPaste = 1 << 1,
}

/// <summary>Row <see cref="Row"/> of the screen, as it now reads.</summary>
public readonly record struct TerminalRowChange(int Row, TerminalLine Line);

/// <summary>
/// What a screen changed since the last frame was taken (<see cref="TerminalScreen.TakeFrame"/>): the lines that left its top, in order;
/// how many rows it has; the rows written since, each as it now reads; and where the cursor stands. A display applies one to catch up
/// (<see cref="TerminalDisplay.Apply"/>) — never the screen itself, which the program's output goes on changing on another thread.
/// </summary>
public sealed record TerminalFrame(
    IReadOnlyList<TerminalLine> Scrolled,
    int Rows,
    IReadOnlyList<TerminalRowChange> Changed,
    int CursorRow,
    int CursorColumn,
    bool CursorVisible,
    bool AltScreen,
    TerminalModes Modes = TerminalModes.None)
{
    /// <summary>Whether the frame changes nothing a display shows but, perhaps, where the cursor is.</summary>
    public bool IsQuiet => Scrolled.Count == 0 && Changed.Count == 0;
}
