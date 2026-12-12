using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Nexaflow.Markdown.Layout;
using UglyToad.PdfPig.Content;

namespace Nexaflow.Features.Pdf.Reading;

/// <summary>
/// A PDF's words and lines in the order they are read. A PDF places glyphs, not text, and a word processor places them from the left
/// whatever the script: so the letters of a right-to-left word — Hebrew, Arabic, Syriac, Thaana, N'Ko — stand on the page last first, and so
/// do the words of a right-to-left line, while the numbers and the left-to-right words among them read as they stand. The bidirectional
/// algorithm's reordering undoes itself (<see cref="BidiReordering"/>), so run over the letters of a word, or the words of a line, as they
/// stand, it gives back the order they were written in.
/// </summary>
internal static class PdfReadingDirection
{
    /// <summary>
    /// Whether <paramref name="next"/> stands on the line <paramref name="last"/> does: both written across the page, on the one baseline.
    /// A word set any other way is a line of its own.
    /// </summary>
    public static bool OnOneLine(Word last, Word next) =>
        last.TextOrientation == TextOrientation.Horizontal && next.TextOrientation == TextOrientation.Horizontal
        && Math.Abs(last.Letters[0].StartBaseLine.Y - next.Letters[0].StartBaseLine.Y)
           <= Math.Max(last.BoundingBox.Height, next.BoundingBox.Height) / 4;

    /// <summary>
    /// <paramref name="letters"/> without the spaces that lie on a letter of their own line. A word processor sets the space after a
    /// right-to-left word where the word's run begins, on its first letter as it stands — a space that separates nothing on the page, and that
    /// a word extractor taking a line's letters from the left would cut the word at. A page with no right-to-left letter is handed back as it is.
    /// </summary>
    public static IReadOnlyList<Letter> Separating(IReadOnlyList<Letter> letters)
    {
        if (!letters.Any(static letter => BidiReordering.Of(letter.Value) is BidiKind.RightToLeft)) return letters;

        // A line's letters from the left, as a word extractor takes them: a space starting inside the letter before it lies on that letter.
        HashSet<Letter>? lying = null;
        Letter? last = null;
        foreach (var letter in letters.OrderByDescending(static letter => letter.Location.Y).ThenBy(static letter => letter.Location.X))
        {
            if (!string.IsNullOrWhiteSpace(letter.Value))
            {
                last = letter;
                continue;
            }

            if (last is not null && Math.Abs(last.Location.Y - letter.Location.Y) <= 0.5
                && letter.Location.X < last.Location.X + last.Width - (letter.Width / 2))
                (lying ??= new HashSet<Letter>(ReferenceEqualityComparer.Instance)).Add(letter);
        }

        return lying is null ? letters : [.. letters.Where(letter => !lying.Contains(letter))];
    }

    /// <summary>
    /// The words of one line, as they stand from the left, read in the order they were written and joined by
    /// <paramref name="separator"/>. A line holding more right-to-left letters than left-to-right ones is read from its right.
    /// </summary>
    public static string Line(IReadOnlyList<Word> words, string separator = " ")
    {
        var texts = new string[words.Count];
        var kinds = new BidiKind[words.Count];
        int rightToLeft = 0, leftToRight = 0;
        for (var at = 0; at < words.Count; at++)
        {
            texts[at] = Text(words[at]);
            kinds[at] = BidiKind.Neutral;
            foreach (var letter in words[at].Letters)
                switch (BidiReordering.Of(letter.Value))
                {
                    case BidiKind.RightToLeft:
                        rightToLeft++;
                        kinds[at] = BidiKind.RightToLeft;
                        break;
                    case BidiKind.LeftToRight:
                        leftToRight++;
                        if (kinds[at] is not BidiKind.RightToLeft) kinds[at] = BidiKind.LeftToRight;
                        break;
                    case BidiKind.Number when kinds[at] is BidiKind.Neutral:
                        kinds[at] = BidiKind.Number;
                        break;
                }
        }

        if (rightToLeft == 0) return string.Join(separator, texts);

        var line = new StringBuilder();
        foreach (var at in BidiReordering.Order(BidiReordering.LevelsSeen(kinds, rightToLeft > leftToRight)))
        {
            if (line.Length > 0) line.Append(separator);
            line.Append(texts[at]);
        }

        return line.ToString();
    }

    /// <summary>The letters of one word, as they stand from the left, read in the order they were written.</summary>
    public static string Text(Word word)
    {
        var letters = word.Letters;
        var kinds = new BidiKind[letters.Count];
        var rightToLeft = false;
        for (var at = 0; at < letters.Count; at++)
        {
            kinds[at] = BidiReordering.Of(letters[at].Value);
            rightToLeft |= kinds[at] is BidiKind.RightToLeft;
        }

        if (!rightToLeft) return word.Text;

        var levels = BidiReordering.LevelsSeen(kinds, rightToLeft: true);
        var text = new StringBuilder(word.Text.Length);
        foreach (var at in BidiReordering.Order(levels))
            text.Append(kinds[at] is BidiKind.Neutral && levels[at] % 2 == 1 ? BidiReordering.Mirrored(letters[at].Value) : letters[at].Value);
        return text.ToString();
    }
}
