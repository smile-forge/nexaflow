using System.Globalization;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;
using Nexaflow.Visuals.Avalonia.Automation.Text;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation.Text;

/// <summary>
/// A peer's text, read through the bridge as a screen reader reads it — every member of UI Automation's text pattern and of a
/// text range, called down the COM vtables, answered by the peer's own <see cref="ITextPatternProvider"/>, with places turned
/// between the screen and the window and values into UI Automation's forms on the way.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Automation has no node in the product tree")]
public partial class TextPatternTests
{
    private const string Words = "alpha beta gamma";

    [TestMethod]
    public void APeerWithText_OffersTheTextPattern_AndAPeerWithoutDoesNot() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        var plain = new Border { Width = 10, Height = 10 };
        using var bridged = Bridged.Showing(new StackPanel { Children = { text, plain } });

        Assert.IsNotNull(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(text)).GetPatternProvider((int)UiaPattern.Text));
        Assert.IsNull(Com.Through<IRawElementProviderSimple>(bridged.NodeOf(plain)).GetPatternProvider((int)UiaPattern.Text));
    });

    [TestMethod]
    public void TheProvider_AnswersItsDocumentSelectionVisibleRangesAndSelectionSupport() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        using var bridged = Bridged.Showing(text);
        var provider = Com.Through<ITextProvider>(bridged.NodeOf(text));
        text.Select(6, 10);

        Assert.AreEqual(Words, Through(provider.GetDocumentRange()).GetText(-1));
        Assert.AreEqual((int)TextSelectionSupport.Single, provider.GetSupportedTextSelection());
        CollectionAssert.AreEqual(new[] { "beta" }, provider.GetSelection().Select(range => Through(range).GetText(-1)).ToArray());
        CollectionAssert.AreEqual(new[] { Words }, provider.GetVisibleRanges().Select(range => Through(range).GetText(-1)).ToArray());
    });

    [TestMethod]
    public void RangeFromPoint_TurnsTheScreenPointIntoTheWindowsPlace_AndRangeFromChildIsTheLinksStretch() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        var link = text.Link(6, 10);
        using var bridged = Bridged.Showing(text);
        var provider = Com.Through<ITextProvider>(bridged.NodeOf(text));

        // The screen point over the middle of the ninth character — "t" of "beta".
        var screen = bridged.Bridge.ToScreen(new Rect(text.Origin.X + 8.5 * FakeText.Advance, text.Origin.Y + 5, 1, 1));
        var atPoint = Through(provider.RangeFromPoint(new UiaPoint(screen.X, screen.Y)));
        atPoint.ExpandToEnclosingUnit((int)TextRangeUnit.Character);

        Assert.AreEqual("t", atPoint.GetText(-1));
        Assert.AreEqual("beta", Through(provider.RangeFromChild(bridged.NodeOf(link))).GetText(-1));
    });

    [TestMethod]
    public void ARange_ClonesComparesAndComparesEndpoints() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        using var bridged = Bridged.Showing(text);
        var whole = Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange());
        var copy = Through(whole.Clone());

        Assert.IsTrue(whole.Compare(copy));
        copy.MoveEndpointByUnit((int)TextRangeEndpoint.Start, (int)TextRangeUnit.Word, 1);

        Assert.IsFalse(whole.Compare(copy));
        Assert.IsTrue(whole.CompareEndpoints((int)TextRangeEndpoint.Start, copy, (int)TextRangeEndpoint.Start) < 0);
        Assert.AreEqual(0, whole.CompareEndpoints((int)TextRangeEndpoint.End, copy, (int)TextRangeEndpoint.End));
        Assert.AreEqual("beta gamma", copy.GetText(-1));
    });

    [TestMethod]
    public void ARange_MovesAndExpandsByUnits() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        using var bridged = Bridged.Showing(text);
        var range = Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange());

        range.ExpandToEnclosingUnit((int)TextRangeUnit.Word);
        Assert.AreEqual("alpha ", range.GetText(-1));

        Assert.AreEqual(2, range.Move((int)TextRangeUnit.Word, 2));
        Assert.AreEqual("gamma", range.GetText(-1));

        Assert.AreEqual(-1, range.Move((int)TextRangeUnit.Word, -1));
        Assert.AreEqual("beta ", range.GetText(-1));

        Assert.AreEqual(-3, range.MoveEndpointByUnit((int)TextRangeEndpoint.Start, (int)TextRangeUnit.Character, -3));
        Assert.AreEqual("ha beta ", range.GetText(-1));
        Assert.AreEqual("ha b", range.GetText(4));
    });

    [TestMethod]
    public void ARangesEndpoint_MovesToAnotherRangesEndpoint() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        using var bridged = Bridged.Showing(text);
        var provider = Com.Through<ITextProvider>(bridged.NodeOf(text));
        var range = Through(provider.GetDocumentRange());
        var beta = Through(range.FindText("beta", false, false)!);

        range.MoveEndpointByRange((int)TextRangeEndpoint.End, beta, (int)TextRangeEndpoint.Start);

        Assert.AreEqual("alpha ", range.GetText(-1));
    });

    [TestMethod]
    public void FindText_FindsForwardBackwardAndIgnoringCase_AndNothingWhereThereIsNothing() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText("ab ab AB");
        using var bridged = Bridged.Showing(text);
        var range = Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange());
        var start = (int)TextRangeEndpoint.Start;

        Assert.AreEqual(0, StartOf(Through(range.FindText("ab", false, false)!)));
        Assert.AreEqual(3, StartOf(Through(range.FindText("ab", true, false)!)));
        Assert.AreEqual(6, StartOf(Through(range.FindText("ab", true, true)!)));
        Assert.IsNull(range.FindText("zz", false, false));

        int StartOf(ITextRangeProvider found)
        {
            var document = Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange());
            document.MoveEndpointByRange((int)TextRangeEndpoint.End, found, start);
            return document.GetText(-1).Length;
        }
    });

    [TestMethod]
    public void AttributeValues_ReachUiAutomationInItsForms() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words) { IsReadOnly = true };
        var link = text.Link(6, 10);
        using var bridged = Bridged.Showing(text);
        var whole = Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange());
        var red = Through(whole.FindText("alpha", false, false)!);

        Assert.AreEqual(true, whole.GetAttributeValue((int)TextRangeAttribute.IsReadOnly));
        Assert.AreEqual(12.0, whole.GetAttributeValue((int)TextRangeAttribute.FontSize));
        Assert.AreEqual("Fake Sans", whole.GetAttributeValue((int)TextRangeAttribute.FontName));
        Assert.AreEqual(CultureInfo.GetCultureInfo("en-GB").LCID, whole.GetAttributeValue((int)TextRangeAttribute.Culture));
        Assert.AreEqual(0x0000FF, red.GetAttributeValue((int)TextRangeAttribute.ForegroundColor), "red, as a COLORREF");
        Assert.AreSame(TextAttributeValue.Mixed, whole.GetAttributeValue((int)TextRangeAttribute.ForegroundColor));
        Assert.AreSame(TextAttributeValue.NotSupported, whole.GetAttributeValue((int)TextRangeAttribute.IsItalic));

        var linked = whole.GetAttributeValue((int)TextRangeAttribute.Link) as ITextRangeProvider;
        Assert.IsNotNull(linked);
        Assert.AreEqual("beta", Through(linked).GetText(-1));
        _ = link;
    });

    [TestMethod]
    public void FindAttribute_SearchesInTheContractsForm() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        using var bridged = Bridged.Showing(text);
        var whole = Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange());
        var black = Colors.Black.R | Colors.Black.G << 8 | Colors.Black.B << 16;

        Assert.AreEqual("alpha", Through(whole.FindAttribute((int)TextRangeAttribute.ForegroundColor, 0x0000FF, false)!).GetText(-1));
        Assert.AreEqual(" beta gamma", Through(whole.FindAttribute((int)TextRangeAttribute.ForegroundColor, black, false)!).GetText(-1));
        Assert.IsNull(whole.FindAttribute((int)TextRangeAttribute.IsItalic, true, false));
    });

    [TestMethod]
    public void BoundingRectangles_AreOnTheScreen_InPixels() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        using var bridged = Bridged.Showing(text);
        var beta = Through(Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange()).FindText("beta", false, false)!);
        var expected = bridged.Bridge.ToScreen(new Rect(text.Origin.X + 6 * FakeText.Advance, text.Origin.Y, 4 * FakeText.Advance, FakeText.LineHeight));

        CollectionAssert.AreEqual(new double[] { expected.X, expected.Y, expected.Width, expected.Height }, beta.GetBoundingRectangles());
    });

    [TestMethod]
    public void TheEnclosingElementAndChildren_AreTheBridgesElements() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        var first = text.Link(0, 5);
        var second = text.Link(11, 16);
        using var bridged = Bridged.Showing(text);
        var whole = Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange());
        var gamma = Through(whole.FindText("gamma", false, false)!);

        Assert.AreSame(bridged.NodeOf(text), whole.GetEnclosingElement());
        CollectionAssert.AreEqual(new object[] { bridged.NodeOf(first), bridged.NodeOf(second) }, whole.GetChildren());
        CollectionAssert.AreEqual(new object[] { bridged.NodeOf(second) }, gamma.GetChildren());
    });

    [TestMethod]
    public void SelectingAndScrolling_ReachTheControl_AndASecondStretchIsRefused() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        using var bridged = Bridged.Showing(text);
        var gamma = Through(Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange()).FindText("gamma", false, false)!);

        gamma.Select();
        gamma.ScrollIntoView(true);

        Assert.AreEqual((11, 16), text.Selection);
        Assert.AreEqual((11, true), text.ScrolledTo);
        Assert.AreEqual(new InvalidOperationException().HResult, Com.FailureOf(gamma.AddToSelection));
        Assert.AreEqual(new InvalidOperationException().HResult, Com.FailureOf(gamma.RemoveFromSelection));
    });

    [TestMethod]
    public void ARangeOfAnotherElement_IsRefused() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        using var bridged = Bridged.Showing(text);
        var range = Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange());

        Assert.AreEqual(new ArgumentException().HResult, Com.FailureOf(() => range.Compare(new ForeignRange())));
    });

    [TestMethod]
    public void TextAndSelectionChanges_AreToldAsUiAutomationsTextEvents() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        using var bridged = Bridged.Showing(text);
        var node = bridged.NodeOf(text);

        text.Select(0, 5);
        text.Type("delta");

        Assert.AreSame(node, bridged.Events.Events(UiaEvent.TextSelectionChanged).Single().Node);
        Assert.AreSame(node, bridged.Events.Events(UiaEvent.TextChanged).Single().Node);
    });

    [TestMethod]
    public void ARangeOfAClosedWindow_SaysItsElementIsGone() => AvaloniaSession.Run(() =>
    {
        var text = new FakeText(Words);
        var bridged = Bridged.Showing(text);
        var range = Through(Com.Through<ITextProvider>(bridged.NodeOf(text)).GetDocumentRange());
        bridged.Dispose();

        Assert.AreEqual(UiaErrors.ElementNotAvailable, Com.FailureOf(() => range.GetText(-1)));
    });

    /// <summary>A range given out, then reached again through COM as UI Automation would hold it.</summary>
    private static ITextRangeProvider Through(ITextRangeProvider range) => Com.Through<ITextRangeProvider>(range);

    /// <summary>A range from somewhere other than the bridge.</summary>
    [System.Runtime.InteropServices.Marshalling.GeneratedComClass]
    private sealed partial class ForeignRange : ITextRangeProvider
    {
        public ITextRangeProvider Clone() => this;
        public bool Compare(ITextRangeProvider range) => false;
        public int CompareEndpoints(int endpoint, ITextRangeProvider targetRange, int targetEndpoint) => 0;
        public void ExpandToEnclosingUnit(int unit) { }
        public ITextRangeProvider? FindAttribute(int attribute, object? value, bool backward) => null;
        public ITextRangeProvider? FindText(string text, bool backward, bool ignoreCase) => null;
        public object? GetAttributeValue(int attribute) => null;
        public double[] GetBoundingRectangles() => [];
        public IRawElementProviderSimple GetEnclosingElement() => throw new NotSupportedException();
        public string GetText(int maxLength) => string.Empty;
        public int Move(int unit, int count) => 0;
        public int MoveEndpointByUnit(int endpoint, int unit, int count) => 0;
        public void MoveEndpointByRange(int endpoint, ITextRangeProvider targetRange, int targetEndpoint) { }
        public void Select() { }
        public void AddToSelection() { }
        public void RemoveFromSelection() { }
        public void ScrollIntoView(bool alignToTop) { }
        public IRawElementProviderSimple[] GetChildren() => [];
    }
}
