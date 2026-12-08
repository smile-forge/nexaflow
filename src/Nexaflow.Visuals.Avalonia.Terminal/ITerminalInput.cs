namespace Nexaflow.Visuals.Avalonia.Terminal;

/// <summary>
/// Where a <see cref="NexaTerminalSurface"/> sends what the person does in it: the page that runs the shell. The surface has already turned
/// keys into what a terminal sends — a special key into its escape sequence, a pasted block into the program's bracketed form — so each
/// member here is a decision the page makes, not a key it has to read.
/// </summary>
public interface ITerminalInput
{
    /// <summary>Text typed, composed or pasted, to go to the shell as it is.</summary>
    void Type(string text);

    /// <summary>A key that is no character — an arrow, Backspace, a Ctrl combination, Ctrl+C with nothing picked out — as the sequence a
    /// terminal sends for it.</summary>
    void Press(string sequence);

    /// <summary>Enter: at a prompt, the typed line runs.</summary>
    void Enter();


    /// <summary>Ctrl+Break: a program that ignored Ctrl+C is ended, the shell kept.</summary>
    void TerminateForeground();

    /// <summary>The surface has room for <paramref name="columns"/> × <paramref name="rows"/> cells, settled after a resize.</summary>
    void Resize(int columns, int rows);
}
