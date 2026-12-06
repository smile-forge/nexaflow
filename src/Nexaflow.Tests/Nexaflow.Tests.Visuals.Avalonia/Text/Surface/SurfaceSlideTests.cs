using Avalonia.Controls.Primitives;
using Avalonia.Headless;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.PlainText;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Surface;

/// <summary>
/// A long document's view moved past what was painted round it: painted again from where the view now stands, the picture's slide taken
/// back to nought before the paint rather than during it — Avalonia refuses a visual that changes what is shown while it is being drawn.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Text has no node in the product tree")]
public class SurfaceSlideTests
{
    [TestMethod]
    public void AJumpFarDownALongDocument_IsPainted_WithoutTheSlideChangingWhileItIsDrawn() => AvaloniaSession.Run(() =>
    {
        var document = new EditedDocument(string.Join("\n", Enumerable.Range(1, 20_000).Select(line => $"Line {line} - lorem ipsum dolor sit amet")));
        var editor = new ContentEditor(document);
        var surface = new NexaTextSurface
        {
            Document = document,
            Editor = editor,
            WrittenIn = TextParser.Language,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        Themed.Showing(surface, window =>
        {
            Assert.IsNotNull(window.CaptureRenderedFrame(), "the top of the document is painted");

            // Far past the screen or two painted round the top: the picture is slid as far as it goes, then painted again.
            editor.ScrollToLine(15_000, ShownPlace.Top);
            Themed.Settle(window);
            Assert.IsNotNull(window.CaptureRenderedFrame(), "the jump is painted, and the paint changes nothing it is drawing");
            Assert.AreEqual(15_000, surface.LinesShown()[0].Number, 1, "painted where the view now stands");

            // And back up, in steps that stay inside what was painted and one that leaves it.
            editor.ScrollToLine(14_990, ShownPlace.Top);
            Themed.Settle(window);
            Assert.IsNotNull(window.CaptureRenderedFrame());
            editor.ScrollToLine(10, ShownPlace.Top);
            Themed.Settle(window);
            Assert.IsNotNull(window.CaptureRenderedFrame());
            Assert.AreEqual(10, surface.LinesShown()[0].Number, 1);
        }, height: 300);
    });

    /// <summary>
    /// A surface that scrolls itself and pads what it shows has a view that does not stand at nought before anything is painted: the first
    /// paint is anchored where the view stands, so it neither moves the picture while it is drawn nor draws it off by the padding.
    /// </summary>
    [TestMethod]
    public void APaddedSurfaceThatScrollsItself_IsFirstPainted_WhereItsViewStands() => AvaloniaSession.Run(() =>
    {
        var document = new EditedDocument(string.Join("\n", Enumerable.Range(1, 200).Select(line => $"Line {line}")));
        var surface = new NexaTextSurface
        {
            Document = document,
            Editor = new ContentEditor(document),
            WrittenIn = TextParser.Language,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ContentPadding = new global::Avalonia.Thickness(24, 18, 24, 18),
        };

        Themed.Showing(surface, window =>
        {
            Assert.IsNotNull(window.CaptureRenderedFrame(), "the first paint changes nothing it is drawing");
            Assert.AreEqual(1, surface.LinesShown()[0].Number, "the first line is the first shown");

            // Where the first line is drawn on the surface is where the surface says it stands.
            var first = surface.LinesShown()[0];
            Assert.IsTrue(first.Top >= 0 && first.Top < 40, $"the first line stands at the top, under its padding (it is at {first.Top})");
        }, height: 300);
    });

    /// <summary>
    /// Magnified on a surface that scrolls itself — as a PDF's zoom buttons do — and then moved far: each is painted again from where the view
    /// then stands, the slide taken back before the paint, never during it.
    /// </summary>
    [TestMethod]
    public void AMagnifiedSurface_IsPainted_WithoutTheSlideChangingWhileItIsDrawn() => AvaloniaSession.Run(() =>
    {
        var document = new EditedDocument(string.Join("\n", Enumerable.Range(1, 5_000).Select(line => $"Line {line} - lorem ipsum dolor sit amet")));
        var editor = new ContentEditor(document);
        var surface = new NexaTextSurface
        {
            Document = document,
            Editor = editor,
            WrittenIn = TextParser.Language,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };

        Themed.Showing(surface, window =>
        {
            Assert.IsNotNull(window.CaptureRenderedFrame());

            editor.ScrollToLine(2_000, ShownPlace.Top);
            Themed.Settle(window);
            Assert.IsNotNull(window.CaptureRenderedFrame());

            surface.Magnification *= 1.25;
            Themed.Settle(window);
            Assert.IsNotNull(window.CaptureRenderedFrame(), "magnified, it is painted again, changing nothing it is drawing");

            surface.Magnification /= 1.25 * 1.25;
            Themed.Settle(window);
            Assert.IsNotNull(window.CaptureRenderedFrame(), "and made smaller");

            editor.ScrollToLine(4_500, ShownPlace.Top);
            Themed.Settle(window);
            Assert.IsNotNull(window.CaptureRenderedFrame(), "and moved far, magnified");
        }, height: 300);
    });
}
