using Avalonia.Input;
using Nexaflow.Terminal;

namespace Nexaflow.Visuals.Avalonia.Terminal;

/// <summary>
/// What a terminal sends for a key that is no character: arrows, editing and function keys — with their modifiers, as xterm encodes them
/// (<c>ESC [ 1 ; 5 A</c> for Ctrl+Up) — Ctrl with a letter as its control code, and Alt with a character as ESC before it. Printable
/// characters are not here: they arrive as text, which honours the keyboard layout and the IME. Enter is not here either: a page decides
/// what it does.
/// </summary>
public static class TerminalKeySequences
{
    /// <summary>The sequence <paramref name="key"/> sends, held with <paramref name="modifiers"/>, while the program has asked for
    /// <paramref name="modes"/>; null for a key a terminal sends nothing of its own for.</summary>
    /// <param name="symbol">The character the key would type (<see cref="KeyEventArgs.KeySymbol"/>), for Alt with a character.</param>
    public static string? Encode(Key key, KeyModifiers modifiers, TerminalModes modes, string? symbol = null)
    {
        bool ctrl  = modifiers.HasFlag(KeyModifiers.Control);
        bool alt   = modifiers.HasFlag(KeyModifiers.Alt);
        bool shift = modifiers.HasFlag(KeyModifiers.Shift);

        // Ctrl with a letter is its control code (Ctrl+C 0x03, Ctrl+D 0x04…) — but not Ctrl+Alt, which is AltGr typing a character.
        if (ctrl && !alt)
        {
            if (key is >= Key.A and <= Key.Z) return ((char)(key - Key.A + 1)).ToString();
            switch (key)
            {
                case Key.Space:            return "\0";
                case Key.OemOpenBrackets:  return "\x1b";
                case Key.OemPipe:          return "\x1c";
                case Key.OemCloseBrackets: return "\x1d";
            }
        }

        // The xterm modifier parameter: 1 + Shift 1 + Alt 2 + Ctrl 4. A plain key has none.
        int modifier = 1 + (shift ? 1 : 0) + (alt ? 2 : 0) + (ctrl ? 4 : 0);
        bool application = modes.HasFlag(TerminalModes.ApplicationCursorKeys) && modifier == 1;

        string? sequence = key switch
        {
            Key.Up       => Cursor('A'),
            Key.Down     => Cursor('B'),
            Key.Right    => Cursor('C'),
            Key.Left     => Cursor('D'),
            Key.Home     => Cursor('H'),
            Key.End      => Cursor('F'),
            Key.Insert   => Tilde(2),
            Key.Delete   => Tilde(3),
            Key.PageUp   => Tilde(5),
            Key.PageDown => Tilde(6),
            Key.F1       => Function('P'),
            Key.F2       => Function('Q'),
            Key.F3       => Function('R'),
            Key.F4       => Function('S'),
            Key.F5       => Tilde(15),
            Key.F6       => Tilde(17),
            Key.F7       => Tilde(18),
            Key.F8       => Tilde(19),
            Key.F9       => Tilde(20),
            Key.F10      => Tilde(21),
            Key.F11      => Tilde(23),
            Key.F12      => Tilde(24),
            Key.Back     => ctrl ? "\b" : alt ? "\x1b\x7f" : "\x7f",
            Key.Tab      => shift ? "\x1b[Z" : ctrl ? null : "\t",
            Key.Escape   => "\x1b",
            _            => null,
        };
        if (sequence is not null) return sequence;

        // Alt with a character (and no Ctrl): ESC before the character, as a shell's line editor reads Meta.
        if (alt && !ctrl && symbol is { Length: 1 } typed && !char.IsControl(typed[0])) return "\x1b" + typed;
        return null;

        string Cursor(char final) => modifier > 1 ? $"\x1b[1;{modifier}{final}" : application ? $"\x1bO{final}" : $"\x1b[{final}";
        string Tilde(int code) => modifier > 1 ? $"\x1b[{code};{modifier}~" : $"\x1b[{code}~";
        string Function(char final) => modifier > 1 ? $"\x1b[1;{modifier}{final}" : $"\x1bO{final}";
    }

    /// <summary>Text to send for <paramref name="pasted"/>: line ends as Enter presses them (a carriage return), and between the brackets
    /// a program that asked for them reads a paste by, from which anything that would end the paste early is taken out.</summary>
    public static string Paste(string pasted, TerminalModes modes)
    {
        var text = pasted.Replace("\r\n", "\r").Replace('\n', '\r');
        if (!modes.HasFlag(TerminalModes.BracketedPaste)) return text;
        return "\x1b[200~" + text.Replace("\x1b[201~", string.Empty) + "\x1b[201~";
    }
}
