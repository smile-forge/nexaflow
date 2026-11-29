using System.Collections.Generic;
using System.Linq;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Latex;
using Nexaflow.Markdown.Ast;
using Nexaflow.Localization;

using Nexaflow.Markdown.Engine.Latex;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Latex;

/// <summary>
/// Reading a formula without drawing it — whether it is written correctly, and where it is not.
/// <para>
/// The same parse that decides what a reader sees, asked as a question instead of a picture. Anything
/// wanting to know whether a formula is finished should ask here rather than deciding for itself: a
/// second opinion about what counts as well-formed is a second grammar, and the two would disagree
/// the first time either learned something. The typeset formula on screen and the answer given here
/// come from one parser, so what the reader is looking at and what a caller was told cannot differ.
/// </para>
/// <para>
/// Costs a parse and no typesetting, which is what makes it usable on every keystroke and off the UI
/// thread — no glyphs are measured and nothing is laid out. The reading's stages are told the medium and
/// the style the formula would be drawn in, as every reading is, so the caller names them.
/// </para>
/// </summary>
public static class LatexSyntax
{
    /// <summary>
    /// What could not be read in <paramref name="latex"/>, in its own offsets. Empty when all of it
    /// was understood.
    /// </summary>
    public static IReadOnlyList<LayoutDiagnostic> Check(ILayoutMedium medium, LayoutStyle style, string? latex)
    {
        if (string.IsNullOrWhiteSpace(latex)) return [];

        try
        {
            // Holes asked for, because this is the question "is what has been written finished?" and an
            // argument left empty is exactly the case where the answer is no. Without them `\frac{}{2}`
            // reads as perfectly well-formed and a solver is handed a fraction with nothing on top.
            //
            // The same reading the renderer works from, and now literally so: one call, one tree, and
            // the complaints are what the pieces of it say about themselves rather than a second list
            // kept alongside. What can be drawn is what the reading's own stages say each name means, which
            // is what the renderer sets from — so `a\ b` and every `\,` read here exactly as they draw.
            var reading = OffScreen.Read(medium, style, "latex", latex, writing: true);

            return reading.Root.SelfAndDescendants()
                .Where(part => part.Node.Trouble is not null)
                .Select(part => LayoutDiagnostic.Of(part, part.Node.Trouble!))
                .ToList();
        }
        catch
        {
            // Nothing at all could be made of it, which is the strongest kind of "not yet".
            return [new LayoutDiagnostic(0, latex.Length, Str.Get("Markdown.Latex.NotAFormula"))];
        }
    }

    /// <summary>
    /// Whether the whole of <paramref name="latex"/> could be read. False for a formula still being
    /// written, which is most of them most of the time.
    /// </summary>
    public static bool IsWellFormed(ILayoutMedium medium, LayoutStyle style, string? latex) => Check(medium, style, latex).Count == 0;
}
