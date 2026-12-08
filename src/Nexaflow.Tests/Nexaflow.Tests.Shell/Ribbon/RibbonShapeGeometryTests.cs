using Avalonia;

using Nexaflow.Shell.Controls.Ribbon;
using Nexaflow.Session.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Ribbon;

/// <summary>
/// Every shape must draw inside its button with room for its outline, and a badge — the same for every button that wears it — must
/// be built once and shared, since the ribbon draws it in every window.
/// </summary>
[TestClass]
[CoversNode("ribbon-button-shape")]
public class RibbonShapeGeometryTests
{
    [TestMethod]
    public void Frames_StayInsideTheButton() => HeadlessShell.Run(() =>
    {
        var size = new Size(62, 64);
        foreach (var shape in Enum.GetValues<RibbonButtonShape>())
            foreach (var compact in new[] { false, true })
                foreach (var stroke in new[] { 0d, 3d })
                {
                    var bounds = RibbonShapeGeometry.Frame(shape, size, compact, stroke).Bounds;
                    var what   = $"{shape} compact={compact} stroke={stroke}: {bounds}";
                    Assert.IsTrue(bounds.Width > 0 && bounds.Height > 0, what);
                    Assert.IsTrue(bounds.Left >= AtLeast(stroke / 2) && bounds.Top >= AtLeast(stroke / 2), what);
                    Assert.IsTrue(bounds.Right <= AtMost(size.Width - stroke / 2), what);
                    Assert.IsTrue(bounds.Bottom <= AtMost(size.Height - stroke / 2), what);
                }
    });

    [TestMethod]
    public void Badges_AreTheIconShapes()
    {
        Assert.IsTrue(RibbonShapeGeometry.IsBadge(RibbonButtonShape.Circle));
        Assert.IsTrue(RibbonShapeGeometry.IsBadge(RibbonButtonShape.Squircle));
        Assert.IsTrue(RibbonShapeGeometry.IsBadge(RibbonButtonShape.Hexagon));
        Assert.IsFalse(RibbonShapeGeometry.IsBadge(RibbonButtonShape.Pill));
        Assert.IsNull(RibbonShapeGeometry.Badge(RibbonButtonShape.Rounded, compact: false, RibbonBorderWeight.None));
    }

    [TestMethod]
    public void Badges_AreBuiltOnce_AndShared() => HeadlessShell.Run(() =>
    {
        var a = RibbonShapeGeometry.Badge(RibbonButtonShape.Squircle, compact: true, RibbonBorderWeight.Thin);
        var b = RibbonShapeGeometry.Badge(RibbonButtonShape.Squircle, compact: true, RibbonBorderWeight.Thin);
        Assert.IsNotNull(a);
        Assert.AreSame(a, b);
    });

    [TestMethod]
    public void Badges_FitTheirSize() => HeadlessShell.Run(() =>
    {
        foreach (var shape in new[] { RibbonButtonShape.Circle, RibbonButtonShape.Squircle, RibbonButtonShape.Hexagon })
        {
            var badge = RibbonShapeGeometry.Badge(shape, compact: false, RibbonBorderWeight.Thick)!.Bounds;
            Assert.IsTrue(badge.Left >= AtLeast(0) && badge.Top >= AtLeast(0), $"{shape}: {badge}");
            Assert.IsTrue(badge.Right <= AtMost(RibbonShapeGeometry.FullBadge) && badge.Bottom <= AtMost(RibbonShapeGeometry.FullBadge), $"{shape}: {badge}");
        }
    });

    /// <summary>
    /// An edge as nearly as the geometry can hold it. Avalonia's Skia paths keep their points in single precision, so a rounded
    /// corner's bounds can land one float step past the exact edge it was built on — that step is the geometry's resolution, not
    /// an outline drawn outside the button.
    /// </summary>
    private static double AtMost(double edge) => MathF.BitIncrement((float)edge);

    private static double AtLeast(double edge) => MathF.BitDecrement((float)edge);
}
