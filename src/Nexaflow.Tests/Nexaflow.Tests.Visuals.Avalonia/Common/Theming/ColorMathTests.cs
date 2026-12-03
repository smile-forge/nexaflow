using Avalonia.Media;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Theming;

/// <summary>The picker's square and strips drag in HSV (Avalonia's own <see cref="HsvColor"/>) and write RGB, so the conversion
/// must round-trip exactly; the contrast readout must agree with WCAG's own reference points.</summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ColorMathTests
{
    [TestMethod]
    [DataRow(255, 0, 0)]
    [DataRow(0, 255, 0)]
    [DataRow(0, 0, 255)]
    [DataRow(79, 142, 247)]
    [DataRow(18, 18, 18)]
    [DataRow(255, 255, 255)]
    [DataRow(200, 120, 33)]
    public void Hsv_RoundTripsRgb(int r, int g, int b)
    {
        var colour = Color.FromRgb((byte)r, (byte)g, (byte)b);
        Assert.AreEqual(colour, new HsvColor(colour).ToRgb());
    }

    [TestMethod]
    public void Hsv_PrimaryHues()
    {
        Assert.AreEqual(0,   new HsvColor(Colors.Red).H, 1e-9);
        Assert.AreEqual(120, new HsvColor(Color.FromRgb(0, 255, 0)).H, 1e-9);
        Assert.AreEqual(240, new HsvColor(Colors.Blue).H, 1e-9);
    }

    [TestMethod]
    [DataRow(0x40)]
    [DataRow(0x01)]
    [DataRow(0xFE)]
    public void Hsv_KeepsAlpha(int alpha)
        => Assert.AreEqual((byte)alpha, new HsvColor(Color.FromArgb((byte)alpha, 200, 120, 33)).ToRgb().A);

    [TestMethod]
    public void Hsv_HueWrapsAround() => Assert.AreEqual(HsvColor.FromHsv(0, 1, 1).ToRgb(), HsvColor.FromHsv(360, 1, 1).ToRgb());

    [TestMethod]
    public void Contrast_BlackOnWhiteIs21() => Assert.AreEqual(21, ColorContrast.Ratio(Colors.Black, Colors.White), 1e-9);

    [TestMethod]
    public void Contrast_SameColourIs1() => Assert.AreEqual(1, ColorContrast.Ratio(Colors.Teal, Colors.Teal), 1e-9);

    [TestMethod]
    public void Contrast_IsSymmetric()
        => Assert.AreEqual(ColorContrast.Ratio(Colors.Navy, Colors.Gold), ColorContrast.Ratio(Colors.Gold, Colors.Navy), 1e-9);
}
