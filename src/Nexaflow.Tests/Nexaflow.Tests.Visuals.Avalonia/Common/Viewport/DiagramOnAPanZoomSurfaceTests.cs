using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewport;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Viewport;

/// <summary>
/// A graph diagram on the pan/zoom surface — how a host shows one too big for any panel it has, which is every import tree the PE
/// inspector draws. The graph is written in alone with its width unlimited, laid out at whatever size that comes to, and the
/// surface reckons with that size by itself, fits it, and keeps the reader's zoom when a part of it is revealed. Its overview is
/// the host's picture of the graph, because a graph is known by its shape.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("visuals-viewport")]
public class DiagramOnAPanZoomSurfaceTests
{
    private const double PanelWidth = 400, PanelHeight = 300;

    /// <summary>A root with <paramref name="children"/> children: far wider than any panel it is put in, from a dozen.</summary>
    private static string Fanned(int children) =>
        "graph TD\n" + string.Concat(Enumerable.Range(0, children).Select(at => $"  root --> c{at}[\"Child {at}\"]\n"));

    private static void Showing(string diagram, Action<PanZoomSurface, NexaTextSurface, Window> test) => AvaloniaSession.Run(() =>
    {
        var text = new NexaTextSurface { WrittenIn = "mermaid", UnlimitedWidth = true };
        text.Document.Load(diagram);
        var surface = new PanZoomSurface { ZoomOnPlainWheel = true, Content = text };

        Themed.Showing(surface, window => test(surface, text, window), PanelWidth, PanelHeight);
    });

    [TestMethod]
    public void TheSurfaceReckonsWithTheSizeTheDiagramsOwnLayoutCameTo_AndFitsIt() => Showing(Fanned(12), (surface, text, _) =>
    {
        var laid  = text.LaidOut.Size;
        var scale = surface.View.Scale;

        Assert.IsTrue(laid.Width > PanelWidth, $"a twelve-way fan is {laid.Width} across, which no {PanelWidth} panel holds");
        Assert.IsTrue(scale is > 0 and < 1, $"scaled down to fit with no extent from its host, not shown at {scale:P0}");
        Assert.IsTrue(laid.Width * scale <= PanelWidth + 1 && laid.Height * scale <= PanelHeight + 1,
                      $"all of it on the page: {laid.Width * scale} × {laid.Height * scale}");
    });

    [TestMethod]
    public void SomethingSmallEnough_IsLeftAtItsOwnSize() => Showing(Fanned(1), (surface, _, _) =>
        Assert.AreEqual(1, surface.View.Scale, 1e-9, "a two-node graph blown up to fill the panel looks broken rather than helpful"));

    [TestMethod]
    public void RevealingAPartOfIt_LeavesTheZoomAlone_AndWhatIsOnScreenMovesNothing() => Showing(Fanned(12), (surface, text, _) =>
    {
        var laid   = text.LaidOut.Size;
        var fitted = surface.View;

        surface.Reveal(new CanvasBounds(0, 0, laid.Width / 4, laid.Height / 4));
        Assert.AreEqual(fitted, surface.View, "already on screen: nothing to do, so nothing done");

        // Well off the bottom of what is on screen, as a graph that has just grown downward is.
        var band = new CanvasBounds(0, laid.Height * 4, laid.Width, laid.Height * 4 + 200);
        surface.Reveal(band);

        var (scale, _, down) = surface.View;
        Assert.AreEqual(fitted.Scale, scale, 1e-9, "the zoom is the reader's and is not touched");
        Assert.IsTrue(band.MinY * scale + down >= -1 && band.MaxY * scale + down <= PanelHeight + 1,
                      $"and the band is on the page: {band.MinY * scale + down}..{band.MaxY * scale + down}");
    });

    [TestMethod]
    public void TheOverview_IsTheHostsPictureOfTheGraph() => Showing(Fanned(12), (surface, text, window) =>
    {
        var picture = new GraphPicture(text);
        surface.Overview = picture;

        surface.ZoomTo(1);
        window.CaptureRenderedFrame();

        Assert.IsTrue(picture.Drawn > 0, "drawn as the view moves, rather than the overview drawing a box");
        Assert.AreEqual(1, picture.Taken, "and taken once, not once per paint");
    });

    /// <summary>A host's overview: the graph painted small, kept until the graph changes.</summary>
    private sealed class GraphPicture(NexaTextSurface text) : IPanZoomOverview
    {
        private Bitmap? _picture;

        public int Drawn { get; private set; }
        public int Taken { get; private set; }

        public event EventHandler? Changed { add { } remove { } }

        public void Draw(DrawingContext context, OverviewPlacement placement)
        {
            Drawn++;
            if (_picture is null)
            {
                Taken++;
                _picture = text.CapturePicture(new Size(168, 112));
            }

            var laid = text.LaidOut.Size;
            if (_picture is not null) context.DrawImage(_picture, placement.Of(new Rect(0, 0, laid.Width, laid.Height)));
        }
    }
}
