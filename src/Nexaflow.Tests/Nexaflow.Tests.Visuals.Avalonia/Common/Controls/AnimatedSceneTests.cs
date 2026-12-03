using Avalonia;
using Avalonia.Controls;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>
/// What every scene leans on: a stagger enters a running cycle part-way rather than delaying it (a delayed element sits at its
/// authored value, then snaps), and a scene that leaves the window lets go of what it drove, leaving its elements as authored.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class AnimatedSceneTests
{
    /// <summary>A scene of one square whose opacity oscillates 0.2…0.8, a second each way, entered half a second in.</summary>
    private sealed class OneSquare : AnimatedScene
    {
        private readonly Canvas _layer = new();

        public OneSquare() => Content = _layer;

        public Border Square { get; } = new() { Width = 10, Height = 10, Opacity = 1 };

        public int Builds { get; private set; }

        protected override Panel SceneLayer => _layer;

        protected override void BuildScene(double width, double height)
        {
            Builds++;
            _layer.Children.Add(Square);
            Loop(Square, OpacityProperty, 0.2, 0.8, 1, 0.5);
            Entered = Square.Opacity;
        }

        /// <summary>The square's opacity the moment its animation was entered, before any frame has moved it.</summary>
        public double Entered { get; private set; } = double.NaN;
    }

    [TestMethod]
    public void AStagger_EntersTheCycleAtItsPhase_FromTheFirstFrame() => AvaloniaSession.Run(() =>
    {
        var scene = new OneSquare();
        Themed.Showing(scene, _ =>
        {
            Assert.AreEqual(1, scene.Builds, "built once, for the size it was laid out at");
            Assert.AreEqual(0.5, scene.Entered, 1e-9, "half way along its first half-cycle, not at its authored 1");
            Assert.IsTrue(scene.Square.Opacity is >= 0.2 and <= 0.8, "and running round its cycle from there");
            Assert.IsInstanceOfType<global::Avalonia.Media.BitmapCache>(scene.Square.CacheMode, "cached as a texture once built");
        });
    });

    [TestMethod]
    public void LeavingTheWindow_LetsGoOfWhatItDrove() => AvaloniaSession.Run(() =>
    {
        var scene = new OneSquare();
        Themed.Showing(scene, window =>
        {
            Assert.AreNotEqual(1, scene.Square.Opacity, 1e-6);
            window.Content = null;
            Themed.Settle(window);
        });
        Assert.AreEqual(1, scene.Square.Opacity, 1e-6, "unbound, the square is as it was authored");
        Assert.IsNull(scene.Square.Parent, "and out of the cleared layer");
    });

    [TestMethod]
    public void AnOscillation_RunsThereAndBack_AlongASine() => AvaloniaSession.Run(() =>
    {
        var curve = CurveAnimation.Oscillation(10, 20, TimeSpan.FromSeconds(2));

        Assert.AreEqual(TimeSpan.FromSeconds(4), curve.Cycle, "a cycle is there and back");
        Assert.AreEqual(10, curve.ValueAt(TimeSpan.Zero), 1e-9);
        Assert.AreEqual(15, curve.ValueAt(TimeSpan.FromSeconds(1)), 1e-9, "eased: half way in time is half way in value");
        Assert.AreEqual(20, curve.ValueAt(TimeSpan.FromSeconds(2)), 1e-9);
        Assert.AreEqual(15, curve.ValueAt(TimeSpan.FromSeconds(3)), 1e-9, "and back");
        Assert.AreEqual(10, curve.ValueAt(TimeSpan.FromSeconds(4)), 1e-9, "round again");
        Assert.AreEqual(curve.ValueAt(TimeSpan.FromSeconds(3)), curve.ValueAt(TimeSpan.FromSeconds(-1)), 1e-9, "a time before the start is in the cycle before");
    });
}
