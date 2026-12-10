using System.Linq;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Markdown.Latex;
using Nexaflow.Tests.Features.Fixtures;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Latex;

namespace Nexaflow.Tests.Visuals.Markdown.Latex;

/// <summary>
/// "Is this formula finished?" and "what does the renderer complain about?" are one question, asked of one
/// reading. A solver is only handed a formula that is well-formed, so a construct the renderer draws without
/// a word but the check calls unfinished is a formula the reader can see is fine, silently losing its chips.
/// <para>
/// Needs an STA thread for the typesetter's tables. It opens no window and takes no focus.
/// </para>
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("solver-latex-fence")]
public class LatexSyntaxTests
{
    private const double Scale = 16;

    [TestMethod]
    public void TheCheckComplainsAboutExactlyWhatTheRendererComplainsAbout() => UiThread.Run(() =>
    {
        foreach (var (what, written) in LatexConstructs.Everything)
        {
            var latex = LatexConstructs.Flatten(written);

            // Placeholders on, because the check asks for holes: an empty argument is unfinished to both.
            var drawn = Laying.Formula(latex, Scale, placeholders: true).Trouble
                .Where(d => d.Severity == LayoutSeverity.Error)
                .Select(Said).OrderBy(s => s).ToList();
            var checkedOut = LatexSyntax.Check(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, latex).Select(Said).OrderBy(s => s).ToList();

            CollectionAssert.AreEqual(drawn, checkedOut,
                $"{what}: the check said [{string.Join("; ", checkedOut)}], the renderer [{string.Join("; ", drawn)}]");
        }
    });

    [TestMethod]
    [DataRow(@"a\ b")]
    [DataRow(@"x\hspace{1em}y")]
    [DataRow(@"\frac{1}{2}")]
    [DataRow(@"\sqrt{x}")]
    [DataRow(@"a \not= b")]
    [DataRow(@"a \coloneqq b")]
    public void WhatTheBuilderDrawsItselfIsFinished(string latex) => UiThread.Run(() =>
        Assert.IsTrue(LatexSyntax.IsWellFormed(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, latex),
            $"{latex}: {string.Join("; ", LatexSyntax.Check(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, latex).Select(Said))}"));

    private static string Said(LayoutDiagnostic d) => $"{d.Start}+{d.Length} {d.Message}";
}
