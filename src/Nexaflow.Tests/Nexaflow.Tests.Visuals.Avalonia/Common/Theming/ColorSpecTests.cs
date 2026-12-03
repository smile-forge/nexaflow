using System.Text.Json;
using Avalonia.Media;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Theming;

/// <summary>
/// How a chosen colour is saved and read back. The three forms must round-trip through their string — the same string the
/// WPF shell writes, so a setting saved by one reads in the other — a plain hex string saved before swatches were tokens must
/// still read as that colour, and anything unreadable must fall back to the theme rather than fail a load.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ColorSpecTests
{
    private sealed record Holder(ColorSpec Colour);

    [TestMethod]
    public void Empty_IsTheThemeDefault()
    {
        Assert.IsTrue(ColorSpec.Parse(null).IsDefault);
        Assert.IsTrue(ColorSpec.Parse("").IsDefault);
        Assert.AreEqual(string.Empty, ColorSpec.Default.ToString());
        Assert.IsNull(ColorSpec.Default.ToBrush());
        Assert.IsNull(ColorSpec.Default.Resolve());
    }

    [TestMethod]
    public void Swatch_RoundTripsByShortName()
    {
        var spec = ColorSpec.FromSwatch("Swatch.Teal");
        Assert.AreEqual(ColorSpecKind.Swatch, spec.Kind);
        Assert.AreEqual("Swatch.Teal", spec.SwatchKey);
        Assert.AreEqual("swatch:Teal", spec.ToString());
        Assert.AreEqual(spec, ColorSpec.Parse("swatch:Teal"));
        Assert.AreEqual(spec, ColorSpec.FromSwatch("Teal"));
    }

    [TestMethod]
    public void LegacyHex_ReadsAsCustom_AndIsWrittenAsTheWpfShellWritesIt()
    {
        var spec = ColorSpec.Parse("#FF4F8EF7");
        Assert.AreEqual(ColorSpecKind.Custom, spec.Kind);
        Assert.AreEqual(Color.FromArgb(0xFF, 0x4F, 0x8E, 0xF7), spec.Color);
        Assert.AreEqual("#FF4F8EF7", spec.ToString());
        Assert.AreEqual("#80010203", ColorSpec.Custom(Color.FromArgb(0x80, 1, 2, 3)).ToString(), "upper-case #AARRGGBB, alpha always written");
    }

    [TestMethod]
    public void ShortHex_ReadsAsCustom()
        => Assert.AreEqual(Color.FromRgb(0x11, 0x22, 0x33), ColorSpec.Parse("#112233").Color);

    [TestMethod]
    public void Unreadable_FallsBackToDefault()
    {
        Assert.IsFalse(ColorSpec.TryParse("chartreuse-ish", out _));
        Assert.IsFalse(ColorSpec.TryParse("#GGHHII", out _));
        Assert.IsFalse(ColorSpec.TryParse("swatch:", out _));
        Assert.IsFalse(ColorSpec.TryParse("Red", out _), "a colour's name is not a saved spec: only #hex and swatch: are");
        Assert.IsTrue(ColorSpec.Parse("#GGHHII").IsDefault);
    }

    [TestMethod]
    public void Custom_ResolvesToItsColour()
    {
        var colour = Color.FromArgb(0x80, 1, 2, 3);
        Assert.AreEqual(colour, ColorSpec.Custom(colour).Resolve());
        Assert.AreEqual(colour, ((ISolidColorBrush)ColorSpec.Custom(colour).ToBrush()!).Color);
    }

    [TestMethod]
    public void Json_WritesTheStringAndDefaultAsNull()
    {
        Assert.AreEqual("""{"Colour":"swatch:Red"}""", JsonSerializer.Serialize(new Holder(ColorSpec.FromSwatch("Red"))));
        Assert.AreEqual("""{"Colour":null}""", JsonSerializer.Serialize(new Holder(ColorSpec.Default)));
    }

    [TestMethod]
    public void Json_ReadsEveryForm()
    {
        Assert.AreEqual(ColorSpec.FromSwatch("Red"), JsonSerializer.Deserialize<Holder>("""{"Colour":"swatch:Red"}""")!.Colour);
        Assert.AreEqual(ColorSpec.Custom(Colors.Red), JsonSerializer.Deserialize<Holder>("""{"Colour":"#FFFF0000"}""")!.Colour);
        Assert.IsTrue(JsonSerializer.Deserialize<Holder>("""{"Colour":null}""")!.Colour.IsDefault);
        Assert.IsTrue(JsonSerializer.Deserialize<Holder>("""{}""")!.Colour.IsDefault);
    }
}
