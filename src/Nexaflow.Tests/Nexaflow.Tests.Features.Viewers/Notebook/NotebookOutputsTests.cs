using System;
using System.Linq;
using Nexaflow.Features.Notebook.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Notebook;

/// <summary>
/// What a code cell's stored outputs decode to: the text a kernel printed with the terminal's colour codes taken out, a picture's bytes where
/// the page can draw it and its type where it cannot, the text a drawn picture stands in for marked as such, and a markdown cell's pasted
/// pictures — and what the assistant reads of them all.
/// </summary>
[TestClass]
[CoversNode("notebook-parse")]
public class NotebookOutputsTests
{
    /// <summary>The smallest PNG: its signature alone, base64 — enough to be a picture's bytes, which is all the model decides.</summary>
    private const string Png = "iVBORw0KGgo=";

    private static NotebookCell Cell(string outputs) => NotebookDocument.Parse($$"""
        { "cells": [ { "cell_type": "code", "execution_count": 1, "source": "x", "outputs": [ {{outputs}} ] } ] }
        """).Cells.Single();

    [TestMethod]
    public void ATracebackReadsAsText_ItsTerminalColoursTakenOut()
    {
        var error = Cell("""
            { "output_type": "error", "ename": "ZeroDivisionError", "evalue": "division by zero",
              "traceback": ["\u001b[0;31m---------\u001b[0m\n", "\u001b[0;31mZeroDivisionError\u001b[0m: division by zero"] }
            """).Outputs.Single();

        Assert.IsTrue(error.IsError);
        StringAssert.StartsWith(error.Text, "ZeroDivisionError: division by zero");
        Assert.IsFalse(error.Text.Contains('\u001b'), "IPython writes tracebacks in colour; shown or read, the escapes are noise");
        StringAssert.Contains(error.Text, "---------\nZeroDivisionError: division by zero");
    }

    [TestMethod]
    public void AStreamKnowsWhichOneItWas()
    {
        var cell = Cell("""
            { "output_type": "stream", "name": "stdout", "text": "out\n" },
            { "output_type": "stream", "name": "stderr", "text": "warn\n" }
            """);

        Assert.AreEqual("out\n", cell.Outputs[0].Text, "the text is what was printed, nothing added to it");
        Assert.IsFalse(cell.Outputs[0].IsStandardError);
        Assert.IsTrue(cell.Outputs[1].IsStandardError, "the error stream is set apart from what the code printed");
    }

    [TestMethod]
    public void APictureIsDecoded_AndTheTextBesideItMarkedAsItsStandIn()
    {
        var outputs = Cell($$"""
            { "output_type": "display_data", "data": { "text/plain": "<Figure size 640x480>", "image/png": ["{{Png[..4]}}", "{{Png[4..]}}"] } }
            """).Outputs;

        var (text, picture) = (outputs[0], outputs[1]);
        Assert.IsTrue(text.StandsInForPicture);
        CollectionAssert.AreEqual(Convert.FromBase64String(Png), picture.Picture, "base64 split over lines, as nbformat may write it, joined first");
        Assert.AreEqual("image/png", picture.Text, "what text can say of a picture: its type");
        Assert.IsFalse(picture.IsPictureOnlyNamed);
    }

    [TestMethod]
    public void APictureThePageCannotDraw_IsOnlyNamed_AndLeavesItsTextShown()
    {
        var outputs = Cell("""
            { "output_type": "display_data", "data": { "text/plain": "<IPython.core.display.SVG object>", "image/svg+xml": "<svg/>" } }
            """).Outputs;

        Assert.IsFalse(outputs[0].StandsInForPicture, "nothing is drawn, so the text is all the reader gets");
        Assert.IsTrue(outputs[1].IsPictureOnlyNamed);
        Assert.IsNull(outputs[1].Picture);
    }

    [TestMethod]
    public void OnlyTheFirstDrawablePictureOfAResultIsDecoded()
    {
        var pictures = Cell($$"""
            { "output_type": "execute_result", "data": { "image/png": "{{Png}}", "image/jpeg": "{{Png}}" } }
            """).Outputs;

        Assert.AreEqual(1, pictures.Count(o => o.HasPicture), "one result is one picture, however many forms the kernel offered it in");
    }

    [TestMethod]
    public void BytesThatAreNotBase64_AreNoPicture()
    {
        var picture = Cell("""
            { "output_type": "display_data", "data": { "image/png": "not base64!" } }
            """).Outputs.Single();

        Assert.IsNull(picture.Picture, "a damaged notebook still opens");
    }

    [TestMethod]
    public void AMarkdownCellCarriesItsPastedPictures()
    {
        var cell = NotebookDocument.Parse($$"""
            { "cells": [ { "cell_type": "markdown", "source": "![x](attachment:shot.png)",
                           "attachments": { "shot.png": { "image/png": "{{Png}}" }, "doc.pdf": { "application/pdf": "{{Png}}" } } } ] }
            """).Cells.Single();

        CollectionAssert.AreEquivalent(new[] { "shot.png" }, cell.Attachments.Keys.ToArray(), "only what the page can draw");
    }

    [TestMethod]
    [CoversNode("notebook-ai-act")]
    public void TheAssistantReadsEveryOutputAsText_TheStreamNamed()
    {
        var cell = Cell($$"""
            { "output_type": "stream", "name": "stdout", "text": "The area is 12.566\n" },
            { "output_type": "display_data", "data": { "text/plain": "<Figure>", "image/png": "{{Png}}" } }
            """);

        var read = NotebookTranscript.Cell(4, cell);

        StringAssert.Contains(read, "── Cell 4 (code) ──");
        StringAssert.Contains(read, "[stream] [stdout] The area is 12.566");
        StringAssert.Contains(read, "[result] <Figure>", "the text a picture stands in for is exactly what a reader of text needs");
        StringAssert.Contains(read, "[image] image/png");
    }
}
