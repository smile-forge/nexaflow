using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Viewport;

/// <summary>
/// The pan/zoom surface as a reader meets it, on a 400 × 300 window: what it fits and how far, which of its fits it tells the host
/// about, what the wheel, a drag, the middle button, the chips and a press on the overview do, when the overview shows, and that
/// its chrome is the theme's — retinted by a live switch rather than read once.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("visuals-viewport")]
public class PanZoomSurfaceTests
{
    private const double Tol = 1e-6;

    private static PanZoomSurface Over(double width, double height) => new() { Content = new Border { Width = width, Height = height } };

    private static void Showing(PanZoomSurface surface, Action<Window> test) => Themed.Showing(surface, test, 400, 300);

    private static T Part<T>(PanZoomSurface surface, string? name = null) where T : Control
        => surface.GetVisualDescendants().OfType<T>().Single(c => name is null || c.Name == name);

    /// <summary>Where a point on <paramref name="part"/> is in the window, for the headless pointer.</summary>
    private static Point At(Visual part, Window window, Point on) => part.TranslatePoint(on, window)!.Value;

    [TestMethod]
    public void ContentLargerThanTheViewport_IsFittedWhole_AndTheFitItMadeItselfIsNotReported() => AvaloniaSession.Run(() =>
    {
        var surface  = Over(800, 600);
        var reported = new List<PanZoomView>();
        surface.ViewChanged += (_, e) => reported.Add(e.View);

        Showing(surface, _ =>
        {
            Assert.AreEqual(new PanZoomView(0.5, 0, 0), surface.View, "800 × 600 fitted whole into 400 × 300");
            Assert.AreEqual(50, surface.ZoomPercent, Tol);
            Assert.AreEqual(0, reported.Count, "the surface's own fit is no choice of the reader's");

            surface.ZoomBy(2);
            surface.FitToContent();
            Assert.AreEqual(2, reported.Count, "a zoom and a fit asked for are");
            Assert.AreEqual(surface.View, reported[^1]);
        });
    });

    [TestMethod]
    public void AFit_LeavesSmallContentItsOwnSize_UnlessTheHostLetsItEnlarge_AndNeverPastTheCeiling() => AvaloniaSession.Run(() =>
    {
        double Fitted(double? fitUpTo = null, double? maxScale = null)
        {
            var surface = Over(20, 10);
            if (maxScale is { } most) surface.MaxScale = most;
            if (fitUpTo is { } upTo) surface.FitUpTo = upTo;
            var scale = 0.0;
            Showing(surface, _ => scale = surface.View.Scale);
            return scale;
        }

        Assert.AreEqual(1, Fitted(), Tol, "by default a fit never enlarges");
        Assert.AreEqual(8, Fitted(fitUpTo: 8, maxScale: 16), Tol, "as far as the host allows");
        Assert.AreEqual(20, Fitted(fitUpTo: 100, maxScale: 100), Tol, "and no further than fills the viewport");
        Assert.AreEqual(4, Fitted(fitUpTo: 100, maxScale: 4), Tol, "never past the zoom's ceiling");
    });

    [TestMethod]
    public void AHostsExtent_ArrivingAfterLayout_IsStillFitted_PulledBackByItsOwnCorner() => AvaloniaSession.Run(() =>
    {
        // A board of scattered notes: the content has no size of its own, and the notes sit far from the origin.
        var surface = new PanZoomSurface { Content = new Canvas() };

        Showing(surface, window =>
        {
            Assert.AreEqual(new PanZoomView(1, 0, 0), surface.View, "nothing to fit yet, so nothing fitted");

            surface.Extent = new CanvasBounds(2000, 1000, 2400, 1300);
            Assert.AreEqual(new PanZoomView(1, -2000, -1000), surface.View, "the owed fit is paid, the notes' corner on the viewport's");

            surface.Extent = new CanvasBounds(2000, 1000, 2800, 1600);
            Assert.AreEqual(new PanZoomView(1, -2000, -1000), surface.View, "once fitted, a note dragged further out moves no view");
            Themed.Settle(window);
            Assert.IsTrue(surface.Classes.Contains(":overview"), "but now there is something off screen to navigate to");
        });
    });

    [TestMethod]
    public void TheWheel_ZoomsAboutThePointer_OnlyWithCtrl_UnlessThePlainWheelIsTheSurfaces() => AvaloniaSession.Run(() =>
    {
        var surface = Over(800, 600);
        Showing(surface, window =>
        {
            var was    = surface.View;
            var cursor = new Point(100, 80);
            double contentX = (cursor.X - was.X) / was.Scale, contentY = (cursor.Y - was.Y) / was.Scale;

            window.MouseWheel(cursor, new Vector(0, 1));
            Assert.AreEqual(was, surface.View, "a plain wheel is left to scroll the page the surface is on");

            window.MouseWheel(cursor, new Vector(0, 1), RawInputModifiers.Control);
            var now = surface.View;
            Assert.AreEqual(was.Scale * 1.15, now.Scale, Tol, "Ctrl+wheel zooms one step");
            Assert.AreEqual(cursor.X, contentX * now.Scale + now.X, Tol, "about the pointer: what was under it still is");
            Assert.AreEqual(cursor.Y, contentY * now.Scale + now.Y, Tol);

            surface.ZoomOnPlainWheel = true;
            window.MouseWheel(cursor, new Vector(0, -1));
            Assert.AreEqual(was.Scale, surface.View.Scale, Tol, "a surface that owns its viewport zooms on the plain wheel");
        });
    });

    [TestMethod]
    public void APressThatBarelyMoves_IsAClick_AndOneThatGoesFurther_PansByTheDrag() => AvaloniaSession.Run(() =>
    {
        var surface  = Over(800, 600);
        var reported = 0;
        surface.ViewChanged += (_, _) => reported++;

        Showing(surface, window =>
        {
            var was = surface.View;

            window.MouseDown(new Point(200, 150), MouseButton.Left);
            window.MouseMove(new Point(202, 151), RawInputModifiers.LeftMouseButton);
            Assert.AreEqual(was, surface.View, "three pixels of wander is a click on the content, not a pan");

            window.MouseMove(new Point(240, 170), RawInputModifiers.LeftMouseButton);
            Assert.AreEqual(was with { X = was.X + 40, Y = was.Y + 20 }, surface.View, "past it, the content follows the pointer");

            window.MouseUp(new Point(240, 170), MouseButton.Left);
            window.MouseMove(new Point(300, 200));
            Assert.AreEqual(was with { X = was.X + 40, Y = was.Y + 20 }, surface.View, "and stops when the button is let go");
            Assert.IsTrue(reported > 0, "a pan is the reader's, so it is reported");
        });
    });

    [TestMethod]
    public void TheMiddleButton_PansAtOnce() => AvaloniaSession.Run(() =>
    {
        var surface = Over(800, 600);
        Showing(surface, window =>
        {
            var was = surface.View;

            window.MouseDown(new Point(200, 150), MouseButton.Middle);
            window.MouseMove(new Point(201, 151), RawInputModifiers.MiddleMouseButton);
            window.MouseUp(new Point(201, 151), MouseButton.Middle);

            Assert.AreEqual(was with { X = was.X + 1, Y = was.Y + 1 }, surface.View, "no dead zone: there is nothing else it could mean");
        });
    });

    [TestMethod]
    public void AChipsPress_IsTheChips_AndZoomsAboutTheMiddle_NotAPan() => AvaloniaSession.Run(() =>
    {
        var surface = Over(800, 600);
        Showing(surface, window =>
        {
            var was    = surface.View;
            var zoomIn = Part<Button>(surface, PanZoomSurface.ZoomInPart);
            var on     = At(zoomIn, window, new Point(zoomIn.Bounds.Width / 2, zoomIn.Bounds.Height / 2));

            window.MouseDown(on, MouseButton.Left);
            window.MouseUp(on, MouseButton.Left);

            Assert.AreEqual(was.Scale * 1.25, surface.View.Scale, Tol, "one chip step in");
            Assert.AreEqual(200, (200 - was.X) / was.Scale * surface.View.Scale + surface.View.X, Tol, "about the viewport's middle");
        });
    });

    [TestMethod]
    public void TheOverview_ShowsOnlyWhileSomethingIsOffScreen_AndAPressOnItCentresTheViewThere() => AvaloniaSession.Run(() =>
    {
        var surface = Over(800, 600);
        Showing(surface, window =>
        {
            var overview = Part<PanZoomOverview>(surface);
            Assert.IsFalse(overview.IsEffectivelyVisible, "fitted whole, there is nowhere to navigate to");

            surface.ZoomTo(2);
            Themed.Settle(window);
            Assert.IsTrue(overview.IsEffectivelyVisible, "zoomed in, most of it is off screen");

            // Press where the content's point (600, 450) is drawn on the overview.
            var m  = overview.Mapping!.Value;
            var on = At(overview, window, new Point(m.OffX + (600 - m.MinX) * m.Scale, m.OffY + (450 - m.MinY) * m.Scale));
            window.MouseDown(on, MouseButton.Left);
            window.MouseUp(on, MouseButton.Left);

            var view = surface.View;
            Assert.AreEqual(2, view.Scale, Tol, "the zoom is left as it was");
            Assert.AreEqual(600, (200 - view.X) / view.Scale, Tol, "and the point pressed is in the middle of the viewport");
            Assert.AreEqual(450, (150 - view.Y) / view.Scale, Tol);
        });
    });

    [TestMethod]
    public void ItsChrome_IsTheThemes_RetintedByALiveSwitch_AndTheHostCanTurnTheChipsOff() => AvaloniaSession.Run(() =>
    {
        var surface = Over(800, 600);
        var window  = Themed.Window(surface, 400, 300);
        window.Resources["AccentBrush"] = new SolidColorBrush(Colors.Red);
        window.Show();
        try
        {
            Themed.Settle(window);
            var overview = Part<PanZoomOverview>(surface);
            Assert.AreEqual(Colors.Red, (overview.ItemBrush as ISolidColorBrush)?.Color, "the accent of the theme shown");

            window.Resources["AccentBrush"] = new SolidColorBrush(Colors.Blue);
            Assert.AreEqual(Colors.Blue, (overview.ItemBrush as ISolidColorBrush)?.Color, "and of the next one, without a rebuild");

            Assert.IsTrue(Part<Button>(surface, PanZoomSurface.FitPart).IsEffectivelyVisible);
            surface.ShowZoomChrome = false;
            Assert.IsFalse(Part<Button>(surface, PanZoomSurface.FitPart).IsEffectivelyVisible, "a host with its own zoom chrome turns these off");
        }
        finally
        {
            window.Close();
        }
    });

    [TestMethod]
    public void TheSurface_IsAPaneToUiAutomation_SoTheIdItsHostGivesItFindsIt() => AvaloniaSession.Run(() =>
    {
        var surface = Over(800, 600);
        AutomationProperties.SetAutomationId(surface, "Host_Canvas");

        Showing(surface, _ =>
        {
            var peer = ControlAutomationPeer.CreatePeerForElement(surface);
            Assert.AreEqual(AutomationControlType.Pane, peer.GetAutomationControlType());
            Assert.IsTrue(peer.IsControlElement(), "in the tree a journey walks, not left out of it");
            Assert.AreEqual("Host_Canvas", peer.GetAutomationId());
            Assert.IsTrue(peer.GetChildren().Count > 0, "what it shows sits under it");
        });
    });

    /// <summary>The view as the content is drawn at, which trails <see cref="PanZoomSurface.View"/> while it glides.</summary>
    private static PanZoomView Drawn(PanZoomSurface surface)
    {
        var matrix = surface.GetVisualDescendants().OfType<global::Avalonia.Controls.Presenters.ContentPresenter>()
                            .Select(p => p.RenderTransform).OfType<MatrixTransform>().Single().Matrix;
        return new PanZoomView(matrix.M11, matrix.M31, matrix.M32);
    }

    /// <summary>Turns the clock until the glide under way has landed, as the window's frames would.</summary>
    private static void Frames(Window window, int count = 40)
    {
        for (var frame = 0; frame < count; frame++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            global::Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }
    }

    [TestMethod]
    public void AStepOfTheWheel_Glides_TheViewSaidAtOnce_AndTheDrawingFollowingItThere() => AvaloniaSession.Run(() =>
    {
        var surface = Over(800, 600);
        Showing(surface, window =>
        {
            var was = surface.View;
            window.MouseWheel(new Point(100, 80), new Vector(0, 1), RawInputModifiers.Control);

            Assert.AreEqual(was.Scale * 1.15, surface.View.Scale, Tol, "where the view is going is its view from the moment it is asked");
            var drawn = Drawn(surface);
            Assert.IsTrue(drawn.Scale >= was.Scale && drawn.Scale < surface.View.Scale, "the drawing sets off from where it was, and is still on its way");
            Assert.AreEqual(drawn, surface.ShownView, "what is drawn over the content can follow the drawing, not the destination");

            var shown = new List<PanZoomView>();
            surface.PropertyChanged += (_, e) => { if (e.Property == PanZoomSurface.ShownViewProperty) shown.Add(surface.ShownView); };
            Frames(window);
            Assert.AreEqual(surface.View, Drawn(surface), "and lands where the view went");
            Assert.AreEqual(surface.View, surface.ShownView);
            Assert.IsTrue(shown.Count > 1, "told of the drawn view frame by frame, not once at the end");
        });
    });

    [TestMethod]
    public void AHostsSlowMove_GlidesOverItsOwnLength_AboutThePointTheViewsShare_AndAHandStopsItWhereItIs() => AvaloniaSession.Run(() =>
    {
        var surface = Over(800, 600);
        Showing(surface, window =>
        {
            var from = new PanZoomView(0.5, 0, 0);
            var to = new PanZoomView(0.625, -50, -37.5);   // in on the middle: the content's (400, 300) drawn at the viewport's middle throughout
            surface.RestoreView(from);
            surface.MoveTo(to, TimeSpan.FromSeconds(2));

            Assert.AreEqual(to, surface.View, "where it is going is its view at once");
            Frames(window, 20);
            var drawn = Drawn(surface);
            Assert.IsTrue(drawn.Scale > from.Scale && drawn.Scale < to.Scale, "a while on, still on its way: it takes its own length, not a step's");
            Assert.AreEqual(200, (200 - drawn.X) / drawn.Scale * from.Scale + from.X, 1e-6, "the point the two views share stays put");

            window.MouseDown(new Point(100, 100), MouseButton.Left);
            window.MouseUp(new Point(100, 100), MouseButton.Left);
            Assert.AreEqual(drawn.Scale, surface.View.Scale, 0.02, "a hand stops it where it is drawn");
            Assert.AreEqual(surface.View, Drawn(surface));
        });
    });

    [TestMethod]
    public void AHostsRestoredView_AFitForSomethingNew_AndNoGlideTime_LandAtOnce() => AvaloniaSession.Run(() =>
    {
        var surface = Over(800, 600);
        Showing(surface, _ =>
        {
            surface.RestoreView(new PanZoomView(1, -20, -10));
            Assert.AreEqual(surface.View, Drawn(surface), "a view put back is where the reader left it, not a journey there");

            surface.GlideDuration = TimeSpan.Zero;
            surface.ZoomBy(2);
            Assert.AreEqual(surface.View, Drawn(surface), "with no time to glide, a step lands at once");

            surface.GlideDuration = TimeSpan.FromMilliseconds(180);
            surface.FitToContent(glide: false);
            Assert.AreEqual(surface.View, Drawn(surface), "and so does a fit the host makes for something new");
        });
    });
}
