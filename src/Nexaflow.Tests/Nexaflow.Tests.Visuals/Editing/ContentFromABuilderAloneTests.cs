using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Visuals.Markdown;

namespace Nexaflow.Tests.Visuals.Editing;

/// <summary>
/// A builder is the whole of what a kind of content costs.
///
/// <para>
/// Neither a tune nor a barcode has an element, a caret, a selection or an edit model of its own any
/// more; each is content in its language handed a builder. So this asks the thing that claim rests on —
/// that they take a caret, are typed into, and arrow along — of content assembled exactly as the
/// document assembles it, rather than of a hand-built one.
/// </para>
/// <para>
/// It exists because the claim was made and not checked. Both were said to have lost editing when their
/// elements were deleted; they had not, because what replaced them brought it back. And the one thing
/// that really was lost — where a barcode's value sits inside its fence — went unnoticed for exactly as
/// long as nobody asked.
/// </para>
///
/// Needs an STA thread for WPF's font machinery. It opens no window and takes no focus.
/// </summary>
[TestClass]
[TestCategory("UI")]
public class ContentFromABuilderAloneTests
{
    [TestMethod]
    [CoversNode("abc-editing")]
    public void ATuneTakesACaretAndIsTypedInto() => UiThread.Run(() =>
    {
        var tune = new ShownEngine("X:1\nL:1/8\nK:C\nCDEF|\n", "abc", room: 900);

        Assert.IsTrue(tune.AcceptsCaret, "the engraver named parts of the source, so there is somewhere to stand");
        Assert.IsTrue(tune.Laid.Places.Count > 0);

        tune.TakeCaret(0);
        Assert.IsTrue(tune.HasCaret);

        var was = tune.Document.ToString();
        tune.Type('G');
        Assert.AreNotEqual(was, tune.Document.ToString(), "a note typed into the tune reached its source");
        Assert.IsTrue(tune.MoveCaret(forward: true), "and the arrow walks the places the engraver declared");
    });

    [TestMethod]
    [CoversNode("barcode-editing")]
    public void ABarcodeTakesACaretAndIsTypedInto() => UiThread.Run(() =>
    {
        const string source = "format: CODE128\nvalue: HELLO123";
        var barcode = new ShownEngine(source, "barcode", room: 900);

        Assert.IsTrue(barcode.AcceptsCaret, "a CODE128 prints what was typed, so it can be typed into");

        barcode.TakeCaret(source.IndexOf("HELLO123", System.StringComparison.Ordinal));
        barcode.Type('9');

        Assert.AreEqual("format: CODE128\nvalue: 9HELLO123", barcode.Document.ToString(), "what was typed went into the value, where it was typed");
        Assert.IsTrue(barcode.MoveCaret(forward: true));
    });



    [TestMethod]
    [CoversNode("barcode-editing")]
    public void ABarcodesEmptyValueIsAHoleTypedInto() => UiThread.Run(() =>
    {
        const string source = "format: CODE128\nvalue:";
        var barcode = new ShownEngine(source, "barcode", room: 900);

        Assert.IsTrue(barcode.AcceptsCaret, "the hole where the value goes is somewhere to stand");

        barcode.TakeCaret(source.Length);
        barcode.Type('9');

        Assert.AreEqual("format: CODE128\nvalue:9", barcode.Document.ToString(), "what was typed is the value");
    });
}
