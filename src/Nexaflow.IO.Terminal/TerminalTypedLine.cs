namespace Nexaflow.IO.Terminal;

/// <summary>What is typed at a shell's prompt, and where the cursor stands in it (<see cref="TerminalSession.TypedLine"/>).</summary>
/// <param name="Text">The line as typed so far.</param>
/// <param name="Caret">How far into it the cursor stands.</param>
public sealed record TerminalTypedLine(string Text, int Caret)
{
    /// <summary>Whether the cursor stands at the end of what is typed — where a suggestion can be added.</summary>
    public bool AtEnd => Caret == Text.Length;
}
