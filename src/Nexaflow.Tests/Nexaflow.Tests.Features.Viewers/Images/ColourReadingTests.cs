using Nexaflow.Features.Images.ClientTools;
using Nexaflow.Tests.Fixtures;

using SkiaSharp;

namespace Nexaflow.Tests.Features.Images;

/// <summary>What read_colours tells of a part of a picture: the average of what shows there, and its main colours with their shares.</summary>
[TestClass]
[CoversNode("images-edit-ai")]
public class ColourReadingTests
{
    private static byte[] Pixels(params (SKColor Colour, int Count)[] runs) =>
        [.. runs.SelectMany(run => Enumerable.Repeat(new[] { run.Colour.Red, run.Colour.Green, run.Colour.Blue, run.Colour.Alpha }, run.Count)).SelectMany(p => p)];

    [TestMethod]
    public void ThreeQuartersGreenAndAQuarterRed_AreToldAsTheirAverage_AndEachWithItsShare()
    {
        var green = new SKColor(0x2E, 0x5A, 0x3C);
        var red = new SKColor(0xC0, 0x20, 0x20);

        var reading = ColourReading.Of(Pixels((green, 30), (red, 10)), [])!;

        Assert.AreEqual(new SKColor((byte)Math.Round((0x2E * 30 + 0xC0 * 10) / 40.0), (byte)Math.Round((0x5A * 30 + 0x20 * 10) / 40.0), (byte)Math.Round((0x3C * 30 + 0x20 * 10) / 40.0)),
                        reading.Average);
        Assert.AreEqual(2, reading.Main.Count);
        Assert.AreEqual((green, 0.75), (reading.Main[0].Colour, reading.Main[0].Share));
        Assert.AreEqual((red, 0.25), (reading.Main[1].Colour, reading.Main[1].Share));
    }

    [TestMethod]
    public void WhatIsSelected_CountsAsMuchAsItIsSelected_AndWhatIsTransparent_NotAtAll()
    {
        var green = new SKColor(0x2E, 0x5A, 0x3C);
        var red = new SKColor(0xC0, 0x20, 0x20);
        var clear = new SKColor(0xFF, 0xFF, 0xFF, 0);

        var reading = ColourReading.Of(Pixels((green, 2), (red, 2), (clear, 4)), [255, 255, 0, 0, 255, 255, 255, 255])!;

        Assert.AreEqual(green, reading.Average, "the red is not selected, and what is clear shows nothing");
        Assert.AreEqual(1, reading.Main.Count);
        Assert.IsNull(ColourReading.Of(Pixels((clear, 4)), []), "nothing shows: there is no colour to tell");
    }

    [TestMethod]
    public void AColourCoveringTooLittle_IsNotNamed_PastTheMainOne()
    {
        var green = new SKColor(0x2E, 0x5A, 0x3C);
        var speck = new SKColor(0xF0, 0xF0, 0x10);

        var reading = ColourReading.Of(Pixels((green, 99), (speck, 1)), [])!;

        Assert.AreEqual(1, reading.Main.Count, "a speck of 1% is left out");
        Assert.AreEqual(green, reading.Main[0].Colour);
    }
}
