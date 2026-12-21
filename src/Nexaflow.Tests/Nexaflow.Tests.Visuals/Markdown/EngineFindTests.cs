using System;
using System.Linq;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// Finding and going to a place are the engine's: asked of an engine with nothing showing it, it finds, quotes and marks what it found,
/// stands its view where it is told, and — for content shown whole — says what whatever holds it is to bring onto its screen.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("markdown-finding")]
public class EngineFindTests
{
    [TestMethod]
    public void AWordIsFoundEverywhereItIsWritten_QuotedByItsLine_AndMarkedDownThePage() => UiThread.Run(() =>
    {
        var engine = Laid("# Title\n\nalpha beta\n\ngamma alpha\n", language: ContentLanguages.MarkdownLanguage);

        engine.Find.Word("alpha");

        Assert.AreEqual(2, engine.Find.Found.Count, "every place the word is written is found");
        Assert.AreEqual(0, engine.Find.At, "the first is the one looked at");
        Assert.AreEqual("gamma alpha", engine.Find.Preview(1), "a place is quoted by the line it is on");

        var marks = engine.Find.MarkPositions();
        Assert.AreEqual(2, marks.Count, "every place has its mark");
        Assert.IsTrue(marks[0] < marks[1] && marks.All(mark => mark is >= 0 and <= 1), "marks run down the page in order");

        engine.Find.Stop();
        Assert.AreEqual(0, engine.Find.Found.Count, "stopping forgets what was found");
    });

    [TestMethod]
    public void AViewOfItsOwn_StandsFromALine_AndCentresOne() => UiThread.Run(() =>
    {
        var text = string.Join('\n', Enumerable.Range(1, 200).Select(line => $"line {line}"));
        var engine = Laid(text, ContentLanguages.AsTyped);
        engine.View.Scrolls = true;
        engine.View.Sized(400, 120);

        var fifty = engine.WrittenSource.OffsetOf(49);
        Assert.IsNotNull(engine.StandFrom(fifty), "line fifty stands somewhere");
        Assert.AreEqual(fifty, engine.ShownFrom, "the view stands from the line it was put at");

        Assert.IsNull(engine.ScrollToLine(99, ShownPlace.Centre, 120), "a view of its own is moved, not handed to a holder");
        var hundred = engine.Laid.Root.CaretRect(engine.WrittenSource.OffsetOf(99));
        Assert.AreEqual(60, hundred.Y - engine.View.Origin.Y, hundred.Height, "the line stands half way down the view");
    });

    [TestMethod]
    public void AViewOfItsOwn_CentringALineNearTheEnd_StandsAsFarDownAsItGoes_WithTheLineOnIt() => UiThread.Run(() =>
    {
        var text = string.Join('\n', Enumerable.Range(1, 200).Select(line => $"line {line}"));
        var engine = Laid(text, ContentLanguages.AsTyped);
        engine.View.Scrolls = true;
        engine.View.Sized(400, 120);

        // Stood at the top, the second-last line cannot be: the end holds the view short of it. Centring works from where the line is, not from
        // where standing it at the top left the view, which a half page up from there would carry the line off the foot.
        Assert.IsNull(engine.ScrollToLine(198, ShownPlace.Centre, 120));
        var line = engine.Laid.Root.CaretRect(engine.WrittenSource.OffsetOf(198));
        var view = engine.View.OnScreen!.Value;
        Assert.IsTrue(line.Y >= view.Y - 0.5 && line.Bottom <= view.Bottom + 0.5, $"the line ({line.Y}) is on the screen ({view.Y} to {view.Bottom})");
    });

    [TestMethod]
    public void TextEndingInALineEnd_HasALineAfterIt_WhereItsEndStandsALineTall() => UiThread.Run(() =>
    {
        var engine = Laid("line 1\nline 2\nline 3\n", ContentLanguages.AsTyped);
        var document = engine.WrittenSource;

        var last = engine.Laid.Root.CaretRect(document.OffsetOf(2));
        var end = engine.Laid.Root.CaretRect(document.Length);
        Assert.AreEqual(last.Height, end.Height, 0.5, "the end stands on a line, not against the whole of the text");
        Assert.AreEqual(last.Bottom, end.Y, 0.5, "the line after the last line end");
        Assert.AreEqual(0, end.X, 0.5, "at its start");

        var numbered = engine.LinesBetween(0, end.Bottom + 1);
        Assert.AreEqual(4, numbered[^1].Number, "and numbered beside the page as a line");
    });

    [TestMethod]
    public void TextNotEndingInALineEnd_EndsWhereItsLastLineDoes() => UiThread.Run(() =>
    {
        var engine = Laid("line 1\nline 2\nline 3", ContentLanguages.AsTyped);
        var document = engine.WrittenSource;

        var last = engine.Laid.Root.CaretRect(document.OffsetOf(2));
        var end = engine.Laid.Root.CaretRect(document.Length);
        Assert.AreEqual(last.Y, end.Y, 0.5, "the end is on the last line");
        Assert.AreEqual(last.Height, end.Height, 0.5);
        Assert.IsTrue(end.X > 0, "after what is written on it");
    });

    [TestMethod]
    public void ContentShownWhole_AsksItsHolderToBringAPlaceOntoItsScreen_CentredUnlessItIsThereAlready() => UiThread.Run(() =>
    {
        var text = string.Join('\n', Enumerable.Range(1, 60).Select(line => $"line {line}"));
        var engine = Laid(text, ContentLanguages.AsTyped);
        engine.View.OnScreen = new LayoutRect(0, 0, 400, 100);

        LayoutRect? asked = null;
        engine.Changed += (_, told) =>
        {
            if (told.Has(ContentChanged.Bring)) asked = told.Bring;
        };

        Assert.IsTrue(engine.Places.Go((engine.WrittenSource.OffsetOf(1), 4), choose: false), "the second line is there to show");
        Assert.IsNull(asked, "a place on the screen already is left where it stands");

        var far = engine.WrittenSource.OffsetOf(49);
        Assert.IsTrue(engine.Places.Go((far, 4)), "line fifty is there to show");
        Assert.IsNotNull(asked, "a place off the screen is asked of whatever holds the content");
        Assert.AreEqual(100, asked!.Value.Height, 0.001, "a place shorter than the screen is brought with the screen round it");

        var line = engine.Laid.Root.CaretRect(far);
        Assert.AreEqual(line.Y + (line.Height / 2), asked.Value.Y + 50, line.Height, "and stands half way down it");
        Assert.AreEqual(far, engine.State.SelectionStart, "what was shown is picked out");
    });

    private static ContentEngine Laid(string text, string language)
    {
    var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Dark, language);
        engine.EditedDocument = new EditedDocument(text);
        engine.Show(new ShownAs(AvaloniaStyles.Dark));
        engine.Fit(400);

        return engine;
    }
}
