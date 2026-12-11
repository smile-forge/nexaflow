using Avalonia;
using Avalonia.Controls;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Behaviors;

/// <summary>A rule given in device pixels is that many pixels at every display scale, not a layout unit layout rounding thickens.</summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class DevicePixelsTests
{
    [TestMethod]
    public void APixel_IsTwoThirdsOfALayoutUnit_AtOneAndAHalfTimes()
    {
        var thickness = DevicePixels.InLayout(new Thickness(0, 1, 0, 2), 1.5);

        Assert.AreEqual(0, thickness.Left);
        Assert.AreEqual(1 / 1.5, thickness.Top, 1e-9, "one device pixel: a layout rounding of 1.5 × 2/3 is 1");
        Assert.AreEqual(2 / 1.5, thickness.Bottom, 1e-9);
    }

    [TestMethod]
    public void ABorderShown_TakesItsPixelsAtTheWindowsScale() => AvaloniaSession.Run(() =>
    {
        var border = new Border { Width = 40, Height = 20 };
        DevicePixels.SetBorder(border, new Thickness(0, 1, 0, 0));

        Themed.Showing(border, window =>
        {
            Assert.AreEqual(DevicePixels.InLayout(new Thickness(0, 1, 0, 0), window.RenderScaling), border.BorderThickness);

            DevicePixels.SetBorder(border, new Thickness(1, 0, 0, 0));
            Assert.AreEqual(DevicePixels.InLayout(new Thickness(1, 0, 0, 0), window.RenderScaling), border.BorderThickness,
                            "a change of pixels is taken at once");
        });
    });
}
