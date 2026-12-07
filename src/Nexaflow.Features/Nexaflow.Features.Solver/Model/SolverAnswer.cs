namespace Nexaflow.Features.Solver.Model;

/// <summary>What of an answer is carried forward when it becomes the next definition.</summary>
public static class SolverAnswer
{
    /// <summary>
    /// The part of <paramref name="markdown"/> worth carrying forward, or empty when there is none. The <c>$$</c> fence comes off
    /// first — what goes back has to be something the editor and the solvers can read, not a rendered block — and then only the
    /// right-hand side is kept: an answer reads "input = result", and feeding the whole equation back would ask the next chip to
    /// solve what was just solved.
    /// </summary>
    public static string AsNextDefinition(string markdown)
    {
        var text = StripMathFences(markdown);
        if (text.Length == 0) return text;

        var at = text.LastIndexOf('=');
        return at >= 0 && at < text.Length - 1 ? text[(at + 1)..].Trim() : text;
    }

    /// <summary>Pulls the LaTeX body out of a <c>$$…$$</c> block.</summary>
    private static string StripMathFences(string markdown)
    {
        var text = markdown.Trim();
        if (!text.StartsWith("$$", StringComparison.Ordinal)) return text;

        text = text[2..];
        var end = text.IndexOf("$$", StringComparison.Ordinal);
        if (end >= 0) text = text[..end];
        return text.Trim();
    }
}
