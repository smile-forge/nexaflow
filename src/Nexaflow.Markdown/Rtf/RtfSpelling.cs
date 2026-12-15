using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Markdown.Rtf;

/// <summary>
/// Words as a reader means them, spelled as RTF holds them — what is typed into a document, pasted into it or moved within it.
///
/// <para>
/// <strong>Three characters are RTF's own</strong> — the backslash, and the braces that open and close a group — so each is
/// written behind a backslash. A tab is <c>\tab</c>, a line broken inside a paragraph <c>\line</c> (<see cref="LineBreak"/>), and a
/// line feed the end of a paragraph, <c>\par</c>.
/// </para>
/// <para>
/// <strong>A character past ASCII is written as the character it is</strong> (<c>\u</c>), in a group that says one character stands
/// in for it for a reader that cannot read <c>\u</c> (<c>\uc1</c>). How many stand in is whatever the group it lands in last said,
/// which only a reading of everything before it knows — so the group says it again rather than guess. A byte of a code page would
/// ask the same of the font the words land in.
/// </para>
/// <para>
/// <strong>A control word ends at the first character that cannot be part of it</strong>, so words written straight after one
/// that ended without its space — <c>\b0</c> and then a digit, <c>\par</c> and then a letter — would be read into it. A space goes
/// between, which ends the control word and is nothing else.
/// </para>
/// </summary>
public sealed class RtfSpelling
{
    private RtfSpelling()
    {
    }

    /// <summary>What words carry for a line broken inside a paragraph (U+2028, the line separator), where a line feed ends the paragraph.</summary>
    public const char LineBreak = '\u2028';

    /// <summary>How much of the source before a place says whether a control word is still open there: the longest a control word and its parameter can be.</summary>
    private const int Reach = 48;

    /// <summary>Words as the reader means them, written where a change puts them — what the engine asks of every write nobody has spelled yet.</summary>
    public static ContentChange? Spell(ContentChange change) =>
        Transpiles.Spelling(change, static (part, words, start) =>
            Spelled(words, start > part.Start ? part.Print().AsSpan(Math.Max(0, start - part.Start - Reach), Math.Min(Reach, start - part.Start)) : default));

    /// <summary>
    /// What is written just before <paramref name="at"/>, as far back as a control word can reach — read from <paramref name="read"/>, or from
    /// <paramref name="whole"/> where it reaches back past it.
    /// </summary>
    public static string Before(ContentPart read, Func<ContentPart> whole, int at)
    {
        var from = Math.Max(0, at - Reach);
        var tree = read.Start <= from && at <= read.End ? read : whole();
        return tree.PrintedBetween(Math.Max(from, tree.Start), Math.Min(at, tree.End));
    }

    /// <summary><paramref name="words"/> as RTF writes them, written straight after <paramref name="before"/>.</summary>
    public static string Spelled(string words, ReadOnlySpan<char> before)
    {
        var spelled = new StringBuilder(words.Length + 8);

        if (words.Length > 0 && OpenWord(before) && Continues(words[0])) spelled.Append(' ');

        for (var at = 0; at < words.Length; at++)
        {
            var character = words[at];

            switch (character)
            {
                case '\\' or '{' or '}':
                    spelled.Append('\\').Append(character);
                    break;

                case '\t':
                    spelled.Append(@"\tab ");
                    break;

                // A return and the line feed after it are one end of a paragraph.
                case '\r' when at + 1 < words.Length && words[at + 1] == '\n':
                    break;

                case '\n' or '\r':
                    spelled.Append(@"\par ");
                    break;

                case LineBreak:
                    spelled.Append(@"\line ");
                    break;

                // Every other control character is nothing a reader reads, and RTF has no way to say one.
                case < ' ':
                    break;

                case < (char)0x80:
                    spelled.Append(character);
                    break;

                default:
                    spelled.Append(@"{\uc1");
                    for (; at < words.Length && words[at] >= 0x80 && words[at] != LineBreak; at++)
                        spelled.Append(@"\u").Append((short)words[at]).Append('?');

                    spelled.Append('}');
                    at--;
                    break;
            }
        }

        return spelled.ToString();
    }

    /// <summary>Whether <paramref name="first"/>, written straight after a control word, would be read as part of it — a letter, its parameter, or the space that ends it.</summary>
    private static bool Continues(char first) => char.IsAsciiLetterOrDigit(first) || first is '-' or ' ';

    /// <summary>Whether <paramref name="before"/> ends with a control word that nothing has ended yet: letters behind a backslash, and perhaps a signed parameter.</summary>
    internal static bool OpenWord(ReadOnlySpan<char> before)
    {
        var at = before.Length;

        while (at > 0 && char.IsAsciiDigit(before[at - 1])) at--;
        if (at < before.Length && at > 0 && before[at - 1] == '-') at--;

        var letters = at;
        while (at > 0 && char.IsAsciiLetter(before[at - 1])) at--;

        if (at == letters || at == 0 || before[at - 1] != '\\') return false;

        // The backslash starts a control word only where it is not itself written behind one.
        var slashes = 0;
        for (var back = at - 1; back >= 0 && before[back] == '\\'; back--) slashes++;

        return slashes % 2 == 1;
    }
}
