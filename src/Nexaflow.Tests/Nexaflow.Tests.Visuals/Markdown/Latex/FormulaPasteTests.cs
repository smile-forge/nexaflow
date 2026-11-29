using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Latex;

/// <summary>What is pasted into a formula is the formula it is meant to be, and what is pasted into words is written as it came.</summary>
[TestClass]
[CoversNode("latex-smart-paste")]
public class FormulaPasteTests
{
    [TestMethod]
    public void WhatSaidThisIsMathsComesOffWhatIsPastedIntoAFormula() => UiThread.Run(() =>
    {
        foreach (var (pasted, formula) in new[]
                 {
                     ("$$\\sqrt{x}$$", "\\sqrt{x}"),
                     ("```\n\\frac{a}{b}\n```", "\\frac{a}{b}"),
                     ("\\begin{equation}x^2\\end{equation}", "x^2"),
                 })
        {
            var surface = Alone.Shown("a+", "latex", WpfStyles.Dark);
            surface.Measure(new System.Windows.Size(400, double.PositiveInfinity));
            surface.TakeCaret(2);

            Assert.IsTrue(surface.Paste(pasted), $"the formula took {pasted}");
            Assert.AreEqual("a+" + formula, surface.Markdown, $"pasted as {pasted}");
        }
    });

    [TestMethod]
    public void AFormulaPastedIntoAnEmptyFieldIsTheFormulaAlone() => UiThread.Run(() =>
    {
        // The Solver's field as it opens: nothing written yet, and a formula copied off a page pasted in.
        var surface = Alone.Shown(string.Empty, "latex", WpfStyles.Dark);
        surface.Measure(new System.Windows.Size(400, double.PositiveInfinity));
        surface.TakeCaret(0);

        Assert.IsTrue(surface.Paste("$$\\sqrt{x}$$"), "the formula took it");
        Assert.AreEqual("\\sqrt{x}", surface.Markdown);
    });

    [TestMethod]
    public void DollarsPastedIntoWordsStay() => UiThread.Run(() =>
    {
        var surface = Alone.Document("Words ");
        surface.TakeCaret(6);

        surface.Editor.WritePasted("$x$", "$x$");

        StringAssert.Contains(surface.Markdown, "$x$", "words are not a formula, so what said it was one is kept");
    });
}
