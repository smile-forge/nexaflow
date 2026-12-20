using Avalonia.Automation.Peers;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Text;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Surface;

/// <summary>The surface read as a screen reader reads a document: its text whole, a word at a time, and what is picked out.</summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Text has no node in the product tree")]
public class SurfaceTextPatternTests
{
    [TestMethod]
    public void TheDocument_IsReadAsItsText_AWordAtATime() => AvaloniaSession.Run(() =>
    {
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, Document = new EditedDocument("Read these words") };

        Themed.Showing(surface, window =>
        {
            var text = ControlAutomationPeer.CreatePeerForElement(surface) as ITextPatternProvider
                       ?? throw new AssertFailedException("the surface is not read as text");

            Assert.AreEqual("Read these words", text.DocumentRange.GetText(-1));

            var word = text.DocumentRange.Clone();
            word.MoveEndpointByRange(TextRangeEndpoint.End, word, TextRangeEndpoint.Start);
            word.ExpandToEnclosingUnit(TextRangeUnit.Word);
            StringAssert.StartsWith(word.GetText(-1), "Read");

            Assert.AreEqual(1, word.Move(TextRangeUnit.Word, 1));
            StringAssert.StartsWith(word.GetText(-1), "these");
        });
    });

    [TestMethod]
    public void WhatIsPickedOut_IsTheSelectionRead() => AvaloniaSession.Run(() =>
    {
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, Document = new EditedDocument("Pick me out") };

        Themed.Showing(surface, window =>
        {
            var text = (ITextPatternProvider)ControlAutomationPeer.CreatePeerForElement(surface);
            surface.PickOut((5, 2));

            Assert.AreEqual("me", text.GetSelection().Single().GetText(-1));
        });
    });
}
