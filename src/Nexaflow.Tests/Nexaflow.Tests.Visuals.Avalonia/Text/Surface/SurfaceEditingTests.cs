using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Surface;

/// <summary>
/// The surface over a document the page hands it: what is written through it is written in the document, taken back and written
/// again from the one history, and found.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Text has no node in the product tree")]
public class SurfaceEditingTests
{
    [TestMethod]
    public void WhatIsWritten_IsWrittenInTheDocument_AndTakenBackFromItsHistory() => AvaloniaSession.Run(() =>
    {
        var document = new EditedDocument("hello world");
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, IsReadOnly = false, Document = document };

        Themed.Showing(surface, window =>
        {
            surface.Replace(0, 5, "howdy");
            Assert.AreEqual("howdy world", document.Current.ToString());
            Assert.IsTrue(document.IsDirty);

            surface.Undo();
            Assert.AreEqual("hello world", document.Current.ToString());

            surface.Redo();
            Assert.AreEqual("howdy world", document.Current.ToString());
        });
    });

    [TestMethod]
    public void TwoSurfacesOverOneDocument_ShareWhatIsWritten() => AvaloniaSession.Run(() =>
    {
        var document = new EditedDocument("one two");
        var (left, right) = (new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, IsReadOnly = false, Document = document }, new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, IsReadOnly = false, Document = document });
        var both = new global::Avalonia.Controls.StackPanel { Children = { left, right } };

        Themed.Showing(both, window =>
        {
            left.Replace(0, 3, "six");
            Assert.AreEqual("six two", document.Current.ToString());

            right.Undo();
            Assert.AreEqual("one two", document.Current.ToString(), "either surface takes back what the other wrote");
        });
    });

    [TestMethod]
    public void AWordSearchedFor_IsFoundWhereverItIsWritten() => AvaloniaSession.Run(() =>
    {
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.MarkdownLanguage, Document = new EditedDocument("a cat, a hat, a cat again") };

        Themed.Showing(surface, window =>
        {
            Assert.AreEqual(2, surface.Find("cat"));
            CollectionAssert.AreEqual(new[] { (2, 3), (16, 3) }, surface.Found.ToArray());
        });
    });
}
