using Avalonia.Media.TextFormatting;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A run of words as Avalonia's type engine reads it to set lines: each stretch handed over as a run of its own in the face it is set
/// in — its own, one a stretch is given, or the one a character its face lacks falls back to (<see cref="FacedStretches"/>) — so the
/// whole is still shaped and broken as one run; and ended where a line is to end, where it is to end before the run does.
/// </summary>
/// <param name="stretches">Where the text changes face, in order: from where, and how it is set from there.</param>
/// <param name="end">Where the paragraph is taken to end — the run's own end where nothing says otherwise.</param>
internal sealed class RunSource(string text, FacedStretches stretches, int end) : ITextSource
{
    public RunSource(string text, FacedStretches stretches) : this(text, stretches, text.Length)
    {
    }

    public TextRun? GetTextRun(int textSourceIndex)
    {
        if (textSourceIndex >= end) return new TextEndOfParagraph();

        var all = stretches.All;
        var at = 0;
        for (var next = 1; next < all.Count && all[next].Start <= textSourceIndex; next++) at = next;

        var until = Math.Min(end, at + 1 < all.Count ? all[at + 1].Start : text.Length);
        return new TextCharacters(text.AsMemory(textSourceIndex, until - textSourceIndex), all[at].Setting);
    }
}
