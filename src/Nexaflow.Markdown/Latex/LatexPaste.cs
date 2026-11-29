namespace Nexaflow.Markdown.Latex;

/// <summary>
/// Pasted text as the formula it is meant to be. LaTeX copied from anywhere arrives wrapped in whatever said "this is maths" —
/// <c>$$…$$</c>, <c>\[…\]</c>, <c>\begin{equation}…\end{equation}</c>, a markdown code fence — and pasting into a formula that has
/// already been said, so the wrapper comes off; however many lines it spans fold into one expression.
/// </summary>
public static class LatexPaste
{
    /// <summary>Pasted text as the formula it is meant to be: whatever said "this is maths" taken off,
    /// however many lines folded into one expression, and the ends trimmed. Its own method because every
    /// paste route needs it. The newline is trimmed because a copy almost always carries one and inside an
    /// expression a newline means a space — left on, it's invisible and the first backspace seems to do nothing.
    /// </summary>
    public static string AsFormula(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : Undelimited(text).ReplaceLineEndings(" ").Trim();

    /// <summary>Environments that only say "what follows is maths" — the wrapper, never the formula.
    /// Deliberately a fixed list, not any <c>\begin{…}</c>: <c>matrix</c>, <c>cases</c> and <c>array</c> are
    /// also environments but ARE the formula, and stripping those would take a matrix apart.</summary>
    private static readonly string[] MathEnvironments =
        ["equation", "displaymath", "math", "align", "alignat", "gather", "multline", "eqnarray"];

    /// <summary>Takes the typesetting instructions off a pasted formula, leaving the formula. Keeping them hands the parser
    /// unknown commands and a red wave under the reader's own formula. Stripped repeatedly since wrappers nest; only a pair
    /// around the whole text counts, not one in the middle.
    /// </summary>
    private static string Undelimited(string text)
    {
        var trimmed = text.Trim();

        // Bounded rather than while(true) — a grammar this loose isn't worth trusting with an unbounded loop over user input.
        for (var pass = 0; pass < 8; pass++)
        {
            var stripped = StripOnce(trimmed);
            if (stripped == trimmed) return trimmed.Length == 0 ? text : trimmed;
            trimmed = stripped.Trim();
        }

        return trimmed;
    }

    /// <summary>A markdown code fence around the whole of it, taken off with any info string — the same
    /// kind of wrapper as <c>$$</c>. This is how LaTeX arrives from a browser: copying a formula shown as
    /// code carries an HTML <c>&lt;pre&gt;</c>, converted to a fenced block; left on, the backticks paste in
    /// as opening quotes in TeX. Only a fence opening the first line and closing the last counts — backticks
    /// elsewhere were typed.</summary>
    private static string? Unfenced(string text)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        if (lines.Length < 2) return null;

        var open = lines[0].TrimEnd();
        var fence = new string('`', open.Length - open.TrimStart('`').Length);
        if (fence.Length < 3) return null;

        // The info string is a language name, never code: ```latex is still a fence.
        if (open[fence.Length..].Trim().Contains('`')) return null;

        var last = lines.Length - 1;
        while (last > 0 && lines[last].Trim().Length == 0) last--;
        if (last == 0 || lines[last].Trim() != fence) return null;

        return string.Join("\n", lines[1..last]);
    }

    private static string StripOnce(string text)
    {
        if (Unfenced(text) is { } unfenced) return unfenced;

        (string Open, string Close)[] pairs = [("$$", "$$"), (@"\[", @"\]"), (@"\(", @"\)"), ("$", "$")];

        foreach (var (open, close) in pairs)
        {
            if (text.Length < open.Length + close.Length) continue;
            if (!text.StartsWith(open, StringComparison.Ordinal)) continue;
            if (!text.EndsWith(close, StringComparison.Ordinal)) continue;

            return text[open.Length..^close.Length];
        }

        foreach (var environment in MathEnvironments)
        foreach (var name in new[] { environment, environment + "*" })
        {
            var open = @"\begin{" + name + "}";
            var close = @"\end{" + name + "}";

            if (!text.StartsWith(open, StringComparison.OrdinalIgnoreCase)) continue;
            if (!text.EndsWith(close, StringComparison.OrdinalIgnoreCase)) continue;

            return text[open.Length..^close.Length];
        }

        return text;
    }
}
