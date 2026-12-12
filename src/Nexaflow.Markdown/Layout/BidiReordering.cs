using System.Globalization;
using System.Text;

namespace Nexaflow.Markdown.Layout;

/// <summary>Which way a piece of a line reads, for setting it beside others: by its letters, or with none by its digits.</summary>
public enum BidiKind : byte
{
    /// <summary>Holds a letter of a left-to-right script, and none of a right-to-left one.</summary>
    LeftToRight,

    /// <summary>Holds a letter of a right-to-left script: Hebrew, Arabic, Syriac, Thaana, N'Ko and the like.</summary>
    RightToLeft,

    /// <summary>Digits and no letters: read from the left wherever they stand, and placed by what is around them.</summary>
    Number,

    /// <summary>Spaces, punctuation, symbols, something drawn: read the way what is either side of them reads.</summary>
    Neutral,
}

/// <summary>
/// The Unicode bidirectional algorithm over the pieces of a line — letters, words, runs — each of one <see cref="BidiKind"/>: the level each
/// is given, and the order they then stand in. A right-to-left piece takes an odd level; a number an even one above what surrounds it, so its
/// digits keep their order wherever it stands; a neutral reads as what is either side of it when they agree, and as the line when they do
/// not. The reordering — every run at or above each level turned round, from the highest down to the first odd one — undoes itself: applied
/// to pieces in the order they are written it gives the order they stand in from the left, and applied to pieces as they stand on a page it
/// gives back the order they were written in.
/// </summary>
public static class BidiReordering
{
    /// <summary>
    /// The kind of <paramref name="text"/>: right to left if a letter of it is, else left to right if a letter of it is, else a number if a
    /// digit of it is, else neutral.
    /// </summary>
    public static BidiKind Of(ReadOnlySpan<char> text)
    {
        var kind = BidiKind.Neutral;
        foreach (var rune in text.EnumerateRunes())
            switch (Of(rune))
            {
                case BidiKind.RightToLeft:
                    return BidiKind.RightToLeft;
                case BidiKind.LeftToRight:
                    kind = BidiKind.LeftToRight;
                    break;
                case BidiKind.Number when kind is BidiKind.Neutral:
                    kind = BidiKind.Number;
                    break;
            }

        return kind;
    }

    /// <summary>The kind of one character.</summary>
    public static BidiKind Of(Rune rune)
    {
        var code = rune.Value;

        // Arabic-Indic digits are numbers, read from the left like any other; the two marks say which way they read.
        if (code is >= 0x0660 and <= 0x0669 or >= 0x06F0 and <= 0x06F9) return BidiKind.Number;
        if (code == 0x200F) return BidiKind.RightToLeft;
        if (code == 0x200E) return BidiKind.LeftToRight;

        // Hebrew, Arabic, Syriac, Thaana, N'Ko, Samaritan, Mandaic and their presentation forms, and the right-to-left scripts above the
        // basic plane: their letters and marks read from the right, their punctuation is neutral.
        if (code is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF or >= 0x10800 and <= 0x10FFF
                or >= 0x1E800 and <= 0x1EFFF)
            return Rune.IsLetter(rune) || Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark
                ? BidiKind.RightToLeft
                : BidiKind.Neutral;

        if (Rune.IsDigit(rune)) return BidiKind.Number;
        return Rune.IsLetter(rune) ? BidiKind.LeftToRight : BidiKind.Neutral;
    }

    /// <summary>
    /// The level of each of <paramref name="kinds"/>, pieces in the order they are written, on a line read from the right when
    /// <paramref name="rightToLeft"/>. A number written after left-to-right words is one of them, as one written after right-to-left words
    /// on a line read from the left is one of theirs.
    /// </summary>
    public static int[] LevelsWritten(ReadOnlySpan<BidiKind> kinds, bool rightToLeft)
    {
        var resolved = kinds.ToArray();
        BidiKind? letter = null;
        for (var at = 0; at < resolved.Length; at++)
        {
            if (kinds[at] is BidiKind.LeftToRight or BidiKind.RightToLeft) letter = kinds[at];
            else if (kinds[at] is BidiKind.Number) resolved[at] = Number(rightToLeft, letter, letter);
        }

        return Levels(resolved, rightToLeft);
    }

    /// <summary>
    /// The level of each of <paramref name="kinds"/>, pieces in the order they stand from the left — read back from a page — on a line read
    /// from the right when <paramref name="rightToLeft"/>. Where a number stands says less than where it was written: on a line read from
    /// the right one with left-to-right words to its left is one of them, and on a line read from the left one with right-to-left words
    /// either side is one of theirs.
    /// </summary>
    public static int[] LevelsSeen(ReadOnlySpan<BidiKind> kinds, bool rightToLeft)
    {
        var resolved = kinds.ToArray();
        for (var at = 0; at < resolved.Length; at++)
            if (kinds[at] is BidiKind.Number)
                resolved[at] = Number(rightToLeft, Letter(kinds, at, -1), rightToLeft ? Letter(kinds, at, -1) : Letter(kinds, at, +1));

        return Levels(resolved, rightToLeft);
    }

    /// <summary>
    /// The order the pieces whose levels are <paramref name="levels"/> come in once reordered: the <c>i</c>th of it is the index of the piece
    /// that comes <c>i</c>th.
    /// </summary>
    public static int[] Order(ReadOnlySpan<int> levels)
    {
        var order = new int[levels.Length];
        var highest = 0;
        for (var at = 0; at < order.Length; at++)
        {
            order[at] = at;
            highest = Math.Max(highest, levels[at]);
        }

        for (var level = highest; level >= 1; level--)
            for (var start = 0; start < order.Length;)
            {
                if (levels[order[start]] < level)
                {
                    start++;
                    continue;
                }

                var end = start;
                while (end < order.Length && levels[order[end]] >= level) end++;
                Array.Reverse(order, start, end - start);
                start = end;
            }

        return order;
    }

    /// <summary>A bracket or guillemet facing the other way: as a right-to-left run draws it, and as it was written when read back from one.</summary>
    public static string Mirrored(string value) => value switch
    {
        "(" => ")",
        ")" => "(",
        "[" => "]",
        "]" => "[",
        "{" => "}",
        "}" => "{",
        "<" => ">",
        ">" => "<",
        "«" => "»",
        "»" => "«",
        "‹" => "›",
        "›" => "‹",
        _ => value,
    };

    /// <summary>
    /// What a number reads as: on a line read from the right, with left-to-right words before it, one of them, else a number of its own; on
    /// a line read from the left, with right-to-left words before and after it, a number among them, else part of the line.
    /// </summary>
    private static BidiKind Number(bool rightToLeft, BidiKind? before, BidiKind? after) => rightToLeft
        ? before is BidiKind.LeftToRight ? BidiKind.LeftToRight : BidiKind.Number
        : before is BidiKind.RightToLeft && after is BidiKind.RightToLeft ? BidiKind.Number : BidiKind.LeftToRight;

    /// <summary>The kind of the nearest piece with letters from <paramref name="at"/> towards <paramref name="step"/>; null at the end.</summary>
    private static BidiKind? Letter(ReadOnlySpan<BidiKind> kinds, int at, int step)
    {
        for (var i = at + step; i >= 0 && i < kinds.Length; i += step)
            if (kinds[i] is BidiKind.LeftToRight or BidiKind.RightToLeft)
                return kinds[i];
        return null;
    }

    /// <summary>Neutrals resolved by what is either side of them — a number bearing on them as a right-to-left letter does — then the levels.</summary>
    private static int[] Levels(BidiKind[] resolved, bool rightToLeft)
    {
        var line = rightToLeft ? BidiKind.RightToLeft : BidiKind.LeftToRight;
        for (var start = 0; start < resolved.Length;)
        {
            if (resolved[start] is not BidiKind.Neutral)
            {
                start++;
                continue;
            }

            var end = start;
            while (end < resolved.Length && resolved[end] is BidiKind.Neutral) end++;

            var before = start > 0 ? Bearing(resolved[start - 1]) : line;
            var after = end < resolved.Length ? Bearing(resolved[end]) : line;
            var taken = before == after ? before : line;
            for (var at = start; at < end; at++) resolved[at] = taken;
            start = end;
        }

        var levels = new int[resolved.Length];
        for (var at = 0; at < levels.Length; at++)
            levels[at] = resolved[at] switch
            {
                BidiKind.RightToLeft => 1,
                BidiKind.Number => 2,
                _ => rightToLeft ? 2 : 0,
            };
        return levels;

        static BidiKind Bearing(BidiKind kind) => kind is BidiKind.Number ? BidiKind.RightToLeft : kind;
    }
}
