using System.Linq;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Nexaflow.Visuals.Avalonia.Automation.Text;



using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>A surface's text as a screen reader reads it: a range at a time, by words and lines, found and picked out — never the whole of a long document at once.</summary>
[TestClass]
[TestCategory("Desktop")]
[DoNotParallelize]
[CoversNode("content-text-automation")]
public class SurfaceTextPatternTests
{
    private const string Text = "first line here\nsecond line\nthird";

    [TestMethod]
    public void TheDocumentRange_ReadsTheText_AndALineOfIt() => MarkdownEditorHarness.Run(Text, surface =>
    {
        var text = Provider(surface);

        Assert.AreEqual(Text, text.DocumentRange.GetText(-1));

        var line = text.DocumentRange.Clone();
        line.MoveEndpointByRange(TextRangeEndpoint.End, line, TextRangeEndpoint.Start);
        line.Move(TextRangeUnit.Line, 1);
        Assert.AreEqual("second line\n", line.GetText(-1));
    }, AsTyped);

    [TestMethod]
    public void ARange_GrowsToTheWordItIsIn() => MarkdownEditorHarness.Run(Text, surface =>
    {
        var range = Provider(surface).DocumentRange;
        range.MoveEndpointByUnit(TextRangeEndpoint.Start, TextRangeUnit.Character, 8);
        range.ExpandToEnclosingUnit(TextRangeUnit.Word);

        Assert.AreEqual("line ", range.GetText(-1));
    }, AsTyped);

    [TestMethod]
    public void TextFound_IsARange_AndPickingItOut_PicksItOutInTheView() => MarkdownEditorHarness.Run(Text, surface =>
    {
        var found = Provider(surface).DocumentRange.FindText("SECOND", backward: false, ignoreCase: true);

        Assert.IsNotNull(found);
        found.Select();

        Assert.AreEqual("second", surface.Editor.SelectedText());
        Assert.AreEqual("second", Provider(surface).GetSelection().Single().GetText(-1));
    }, AsTyped);

    [TestMethod]
    public void ALongDocumentsValue_IsAsMuchAsIsHeldAsOneString() => VisualsSession.OnUi(() =>
    {
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.AsTyped, Document = new EditedDocument(new string('a', ContentDocument.RopeFrom * 2)) };
        var value = ControlAutomationPeer.CreatePeerForElement(surface).GetProvider<IValueProvider>()
                    ?? throw new AssertFailedException("the surface has no value to read");

        Assert.AreEqual(ContentDocument.RopeFrom, value.Value!.Length);
    });

    [TestMethod]
    public void ALongDocument_IsAPaneAScreenReaderScrolls_ByAPage_AndToTheEnd() => MarkdownEditorHarness.Run(
        string.Join("\n", Enumerable.Range(1, 400).Select(line => $"line {line}")), surface =>
    {
        var scroll = ControlAutomationPeer.CreatePeerForElement(surface).GetProvider<IScrollProvider>()
                     ?? throw new AssertFailedException("a long document is a pane that scrolls");

        Assert.IsTrue(scroll.VerticallyScrollable);
        Assert.AreEqual(0, scroll.VerticalScrollPercent, 0.01);
        Assert.IsTrue(scroll.VerticalViewSize is > 0 and < 100, $"the view is {scroll.VerticalViewSize}% of the page");

        scroll.Scroll(ScrollAmount.NoAmount, ScrollAmount.LargeIncrement);
        MarkdownEditorHarness.Pump();
        Assert.AreEqual(surface.ViewportHeight, surface.VerticalOffset, 1, "a page on is the view's height on");

        scroll.SetScrollPercent(ScrollPatternIdentifiers.NoScroll, 100);
        MarkdownEditorHarness.Pump();
        Assert.AreEqual(100, scroll.VerticalScrollPercent, 0.5);
    }, AsTyped);

    [TestMethod]
    public void ContentShownWhole_IsNoPaneOfItsOwn() => VisualsSession.OnUi(() =>
    {
        var surface = new NexaTextSurface { WrittenIn = ContentLanguages.AsTyped, Document = new EditedDocument("short") };

        Assert.IsNull(ControlAutomationPeer.CreatePeerForElement(surface).GetProvider<IScrollProvider>(), "whatever holds it scrolls it");
    });

    private static ITextPatternProvider Provider(NexaTextSurface surface) =>
        ControlAutomationPeer.CreatePeerForElement(surface) as ITextPatternProvider
        ?? throw new AssertFailedException("the surface is not read as text");

    private static void AsTyped(NexaTextSurface surface) => surface.WrittenIn = ContentLanguages.AsTyped;
}
