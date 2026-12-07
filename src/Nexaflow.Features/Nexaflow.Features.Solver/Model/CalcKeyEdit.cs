using Nexaflow.Features.Solver.Palette;

namespace Nexaflow.Features.Solver.Model;

/// <summary>A plain-text field as a key finds it, or as the key leaves it: its text and what is selected in it.</summary>
/// <param name="Text">What the field holds.</param>
/// <param name="SelectionStart">Where the selection starts, or the caret where nothing is selected.</param>
/// <param name="SelectionLength">How much is selected; zero for a bare caret.</param>
public readonly record struct CalcField(string Text, int SelectionStart, int SelectionLength);

/// <summary>
/// What pressing a keypad key does to the Calc field — the whole of what makes a keypad feel right: a function brackets what you
/// have selected rather than deleting it, a postfix operator follows a number rather than replacing it, and with nothing selected a
/// bracketing key leaves a selected placeholder so the next keystroke simply types the argument.
/// </summary>
public static class CalcKeyEdit
{
    /// <summary>
    /// <paramref name="field"/> after <paramref name="key"/> is pressed in it, or null when the key has nothing to act on there —
    /// a postfix key at the start, or straight after an operator.
    /// </summary>
    public static CalcField? Apply(CalcField field, PaletteKey key)
    {
        var text = field.Text;
        var at = Math.Clamp(field.SelectionStart, 0, text.Length);
        var length = Math.Clamp(field.SelectionLength, 0, text.Length - at);

        switch (key.InsertKind)
        {
            case KeyInsert.Wrapping:
            {
                var inner = length > 0 ? text.Substring(at, length) : PaletteText.Placeholder;
                var built = key.Insert + inner + key.Close;
                var wrapped = text.Remove(at, length).Insert(at, built);

                // Over a selection the caret goes past what was built; over nothing the placeholder is left selected, to type over.
                return length > 0
                    ? new CalcField(wrapped, at + built.Length, 0)
                    : new CalcField(wrapped, at + key.Insert.Length, inner.Length);
            }

            case KeyInsert.Postfix:
            {
                var end = at + length;
                if (!FollowsAnOperand(text, end)) return null;
                return new CalcField(text.Insert(end, key.Insert), end + key.Insert.Length, 0);
            }

            default:
            {
                var typed = text.Remove(at, length).Insert(at, key.Insert);
                return new CalcField(typed, Math.Max(0, at + key.Insert.Length - key.CaretBack), 0);
            }
        }
    }

    /// <summary>Whether the character before <paramref name="index"/> can be squared, factorialised or similar.</summary>
    private static bool FollowsAnOperand(string text, int index)
    {
        if (index <= 0 || index > text.Length) return false;
        var c = text[index - 1];
        return !char.IsWhiteSpace(c) && c is not ('+' or '-' or '*' or '/' or '^' or '(' or ',' or '%');
    }
}
