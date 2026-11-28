using Nexaflow.Markdown.Latex;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Latex;

/// <summary>Pasted text made the formula it is meant to be: what said "this is maths" taken off, the lines folded into one.</summary>
[TestClass]
[CoversNode("latex-smart-paste")]
public class LatexPasteTests
{
    [TestMethod]
    public void PasteIsCleanedWhicheverRouteItTakes()
    {
        // Cleaning used to happen only where a formula already held the caret. A paste arriving a
        // moment earlier — before anything had adopted one — went in through the other door with its
        // delimiters still attached, and the reader got a formula with dollar signs in it.
        Assert.AreEqual("x^2, x_i, x^{2n}, x_{i,j}",
                        LatexPaste.AsFormula("$x^2, x_i, x^{2n}, x_{i,j}$"));

        Assert.AreEqual(@"\sqrt{x^2+1}", LatexPaste.AsFormula("  \\[\\sqrt{x^2+1}\\]\r\n"));
        Assert.AreEqual("a + b", LatexPaste.AsFormula("a\r\n+ b\r\n"), "one expression, trimmed");
    }

    [TestMethod]
    public void PastingFromAPageThatShowedTheFormulaAsCodeStripsTheFence()
    {
        // Reported from the app, and the whole of why it was visible: a backtick is an opening quote in
        // TeX, so a fence left on arrives as three quotation marks at each end of the formula.
        //
        // It gets there because a browser puts HTML on the clipboard as well as text, and a formula
        // shown on the page as code converts to a fenced block. A fence is the same kind of wrapper as
        // $$ — it says what the text is and is not part of it — so it comes off with the rest.
        Assert.AreEqual(
            @"S (\omega)=\frac{\alpha g^2}{\omega^5}",
            LatexPaste.AsFormula("```\r\n\\begin{equation} S (\\omega)=\\frac{\\alpha g^2}{\\omega^5} \\end{equation}\r\n```"),
            "the fence and the environment inside it both come off");

        Assert.AreEqual("x+1", LatexPaste.AsFormula("```latex\nx+1\n```"),
            "an info string is a language name, not code");

        // Backticks that were actually typed stay: only a fence opening the first line and closing the
        // last is a wrapper, and a formula is not code so nothing else here should touch them.
        Assert.AreEqual("a ` b", LatexPaste.AsFormula("a ` b"));
        Assert.AreEqual("``` x+1 ```", LatexPaste.AsFormula("``` x+1 ```"),
            "all on one line is not a fenced block");
    }
}
