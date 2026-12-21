using System.Reflection;
using System.Runtime.CompilerServices;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.EngineContract;

/// <summary>
/// Content shown, written in, scrolled, searched and painted through nothing but the engine's public face — what a text control in any
/// toolkit is built on. Each test is what such a control does, said the way it would say it.
/// </summary>
[TestClass]
[NoCoverage("the content engine's public contract, proved from outside; maps to no single product node")]
public class EngineContractTests
{
    private const string Document = "# Notes\n\nA needle in the first paragraph.\n\nAnd another needle here.\n";

    [TestMethod]
    [TestCategory("Unit")]
    public void NothingLetsThisSuiteIntoTheEnginesInternals()
    {
        var friends = typeof(ContentEngine).Assembly.GetCustomAttributes<InternalsVisibleToAttribute>()
                                           .Select(friend => friend.AssemblyName)
                                           .Where(name => name.StartsWith(typeof(EngineContractTests).Assembly.GetName().Name!, StringComparison.Ordinal));

        Assert.AreEqual(0, friends.Count(), "the contract is proved with what is public, or it is not proved");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void WhatIsTypedIsWrittenAtTheCaret_AndWhatShowsItIsTold()
    {
        var (engine, told) = Shown(Document);
        engine.Editor.TakeCaret(engine.EditedDocument.Current.Length);

        Assert.IsTrue(engine.Input(new ContentText("x")), "the content took what was typed");

        StringAssert.Contains(engine.EditedDocument.ToString(), "needle here.x\n", "written where the caret stands: the end of the last line");
        Assert.IsTrue(told.Any(change => change.Has(ContentChanged.Typed)), "and whatever shows it was told to hold the caret in sight");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void WhatIsPastedIsWrittenWhereTheCaretIs()
    {
        var (engine, _) = Shown(Document);
        engine.Editor.TakeCaret(0);

        engine.Editor.WritePasted("Pasted ", "Pasted ");

        StringAssert.StartsWith(engine.EditedDocument.ToString(), "# Pasted Notes", "written at the caret, which stands first in the heading's words");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void AKeyMovesTheCaret_AndWhatShowsItIsTold()
    {
        var (engine, told) = Shown(Document);
        engine.Editor.TakeCaret(12);

        Assert.IsTrue(engine.Input(new ContentKey(EditingKey.Left)));

        Assert.AreEqual(11, engine.Editor.Caret, "one place back");
        Assert.IsTrue(told.Any(change => change.Has(ContentChanged.Caret)), "and whatever shows it was told the caret moved");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void ALongDocumentScrollsInItsView_AndWhatShowsItIsTold()
    {
        var (engine, told) = Shown(string.Concat(Enumerable.Range(1, 200).Select(at => $"Paragraph {at}.\n\n")), scrolls: true);

        Assert.IsTrue(engine.View.Extent.Height > 200, $"the page is longer than its view: {engine.View.Extent.Height}");
        Assert.IsTrue(engine.View.CanScroll(100));

        Assert.IsTrue(engine.View.ScrollBy(100), "the view moved down");

        Assert.AreEqual(100, engine.View.ScrolledDown, 1, "as far as it was asked");
        Assert.IsTrue(told.Any(change => change.Has(ContentChanged.View)), "and whatever shows it was told");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void AWordIsFoundWhereverItIsWritten_AndSteppedThrough()
    {
        var (engine, _) = Shown(Document);

        Assert.AreEqual(2, engine.Find.Word("needle"), "both of them");
        Assert.AreEqual(2, engine.Find.Found.Count);

        var first = engine.Find.At;
        Assert.IsTrue(engine.Find.Next());
        Assert.AreNotEqual(first, engine.Find.At, "a step goes to the other one");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void AFrameIsPaintedFromTheLaidTree_WalkedAsItIsDrawn()
    {
        var medium = new HeadlessMedium();
        var (engine, _) = Shown(Document, medium: medium);
        engine.Editor.TakeCaret(0);

        var frame = engine.Frame;
        var words = Drawn(frame.Laid.Root).Where(piece => piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text).ToList();

        CollectionAssert.Contains(words, "Notes", "the heading's words are among what is drawn");
        Assert.IsTrue(frame.ShowsCaret, "the caret is drawn where it is held");
        Assert.IsNotNull(frame.NearScreen(new LayoutRect(0, 0, 400, 200)), "and a screen's worth of it stands near the top");
        Assert.IsTrue(medium.Shaped.Contains("Notes"), "set by the medium it was laid in");
    }

    /// <summary>Every piece drawn, from <paramref name="piece"/> down, in the order a painter walks them.</summary>
    private static IEnumerable<LayoutPiece> Drawn(LayoutPiece piece)
    {
        yield return piece;
        foreach (var child in piece.DrawnChildren)
            foreach (var drawn in Drawn(child))
                yield return drawn;
    }

    /// <summary><paramref name="markdown"/> shown and written in, laid 400 wide — in a view 200 tall where it scrolls itself — and every change it tells, kept.</summary>
    private static (ContentEngine Engine, List<ContentChanges> Told) Shown(string markdown, bool scrolls = false, HeadlessMedium? medium = null)
    {
        medium ??= new HeadlessMedium();
        var style = HeadlessStyle.Of(medium);
        var home = new HeadlessHome();
        var engine = new ContentEngine(medium, style, ContentLanguages.MarkdownLanguage, home);

        var told = new List<ContentChanges>();
        engine.Changed += (_, change) => told.Add(change);

        engine.EditedDocument = new EditedDocument(markdown);
        engine.Show(new ShownAs(style));
        home.Run();
        engine.View.Scrolls = scrolls;

        var room = engine.View.RoomOffered(400, unlimited: false);
        engine.View.Fit(room);
        if (scrolls) engine.View.Sized(400, 200);

        return (engine, told);
    }
}
