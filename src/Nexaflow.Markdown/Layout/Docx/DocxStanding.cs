using System.Runtime.CompilerServices;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>
/// Where the baseline of a line stands in it, as Word's pages measure on screen. Word keeps where its lines fall exactly but draws each in whole
/// pixels: a line's top and foot are rounded, and so, each on its own, are how far its words reach above and below their baseline and the space under
/// them. The baseline stands what is below it up from the foot — so a pixel left over goes above the words — but no higher than what they reach above
/// it needs, and no more than a pixel lower.
/// </summary>
/// <param name="Ascent">How far the line's words reach above their baseline.</param>
/// <param name="Descent">How far they reach below it.</param>
/// <param name="Spacing">What the paragraph's line spacing adds below them.</param>
/// <param name="Lead">How far down the line starts, moved past what left it no room.</param>
/// <param name="Drawn">Whether a picture reaches highest on the line: its top stands on the line's own, with no pixel left over above it.</param>
internal sealed record DocxStanding(double Ascent, double Descent, double Spacing, double Lead = 0, bool Drawn = false)
{
    /// <summary>How each line laid stands, by its tree: what a paragraph's first and last lines are stood by where the paragraph is put down.</summary>
    private static readonly ConditionalWeakTable<LayoutTree, DocxStanding> Lines = [];

    /// <summary>
    /// How far below its top the baseline of a line <paramref name="height"/> tall stands, with <paramref name="after"/> the space after its paragraph
    /// where it is the last of it, and <paramref name="led"/> where it is the first and space stands before it. Where the whole pixels come to more
    /// than the line has, the space under the words gives way; with none, the space before them; with neither, whichever of the words' own two
    /// was rounded up by more.
    /// </summary>
    public double In(double height, double after = 0, bool led = false)
    {
        var (above, below, under) = (Whole(Ascent), Whole(Descent), Spacing + after);
        var rises = Math.Abs(under) < 0.001 && (led || above - Ascent >= below - Descent);

        return Lead + Math.Min(Drawn ? above : above + 1, Math.Max(rises ? above - 2 : above, height - Lead - below - Whole(under)));
    }

    /// <summary>Notes that <paramref name="line"/> stands so.</summary>
    public void Stands(LayoutTree line) => Lines.AddOrUpdate(line, this);

    /// <summary>How <paramref name="line"/> stands, or null for one not laid as a line.</summary>
    public static DocxStanding? Of(LayoutTree line) => Lines.TryGetValue(line, out var stands) ? stands : null;

    /// <summary><paramref name="length"/> in whole pixels, a half going down the page.</summary>
    public static double Whole(double length) => Math.Floor(length + 0.5);
}

/// <summary>
/// Where a paragraph is put down on its page — or what of it stands on one page — and so where each of its lines is drawn. Its room starts on a
/// whole pixel, whatever fraction of one it falls at, and its lines are counted from there. The space before it is part of its first line, in whole
/// pixels of its own, and the space after it part of its last, whose foot is the paragraph's own and is not moved.
/// </summary>
/// <param name="Top">How far down the page its room starts, above the space before it.</param>
/// <param name="Before">The space before it that the paragraph above has not left already.</param>
/// <param name="After">The space after it.</param>
internal readonly record struct DocxParagraphPlace(double Top, double Before, double After)
{
    /// <summary>
    /// How far down the page to put <paramref name="line"/>, <paramref name="height"/> tall and falling <paramref name="y"/> down it, for its baseline
    /// to stand where Word draws it.
    /// </summary>
    public double Stood(LayoutTree line, double y, double height, bool first, bool last)
    {
        var moved = DocxStanding.Whole(Top) - Top;
        if (!(first || last) || DocxStanding.Of(line) is not { } stands) return y + moved;

        var top = first ? DocxStanding.Whole(Top) + DocxStanding.Whole(Before) : y + moved;
        var foot = y + height;
        foot = !last ? foot + moved : After > 0 ? DocxStanding.Whole(foot + After) : foot;

        return top + stands.In(foot - top, last ? After : 0, first && Before > 0) - stands.In(height);
    }
}
