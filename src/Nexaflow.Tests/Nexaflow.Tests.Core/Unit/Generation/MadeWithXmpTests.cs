using Nexaflow.Features.Common;
using Nexaflow.Media.Pictures.Metadata;
using Nexaflow.Media.Png;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit.Generation;

/// <summary>
/// How a picture was made, carried in its own file: written into a PNG, a JPEG or a WebP as XMP and read back whole, the picture
/// itself left the same picture; what a later version of the record holds kept through an older app; another app's XMP kept beside it.
/// </summary>
[TestClass]
[CoversNode("images-made-with")]
public class MadeWithXmpTests
{
    private const string DublinCore = "http://purl.org/dc/elements/1.1/";

    private static MadeWith Record => new()
    {
        Kind = MakingKind.Filled, Prompt = "a red kite", NegativePrompt = "fog",
        Model = new MadeModel("Nexaflow", "qwen-image-edit", "Qwen-Image-Edit", HighQuality: false),
        Aspect = "1:1", Width = 2, Height = 2, Seed = 7, Steps = 30, Guidance = 4.5, GuidanceOwn = true,
        Lora = "ink", LoraStrength = 0.6, Sources = ["AB12", "CD34"], Masked = true, Area = new MadeArea(1, 2, 30, 40),
        Made = new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero), App = "1.9.0",
    };

    [TestMethod]
    public void ARecord_ReadsBackFromAPngAJpegAndAWebp_AsItWasWritten_ThePictureTheSamePicture()
    {
        foreach (var (kind, file) in new[] { ("PNG", Png()), ("JPEG", Jpeg()), ("WebP", Webp()) })
        {
            var written = PictureXmp.WithProperties(file, MadeWith.Namespace, MadeWith.Prefix, Record.Properties(), MadeWith.Lists);
            var read = MadeWith.FromProperties(PictureXmp.Properties(written, MadeWith.Namespace));

            Assert.IsNotNull(read, kind);
            Assert.AreEqual((Record.Kind, Record.Prompt, Record.NegativePrompt, Record.Model, Record.Seed, Record.Steps, Record.Guidance, Record.GuidanceOwn),
                            (read.Kind, read.Prompt, read.NegativePrompt, read.Model, read.Seed, read.Steps, read.Guidance, read.GuidanceOwn), kind);
            Assert.AreEqual((Record.Lora, Record.LoraStrength, Record.Masked, Record.Area, Record.Made, Record.App),
                            (read.Lora, read.LoraStrength, read.Masked, read.Area, read.Made, read.App), kind);
            CollectionAssert.AreEqual(Record.Sources.ToArray(), read.Sources.ToArray(), $"{kind}: the sources, in order");
            Assert.AreEqual(PictureDataHash.Of(file), PictureDataHash.Of(written), $"{kind}: the record is metadata, and the picture is the same picture");
        }
        Assert.IsNull(MadeWith.FromProperties(PictureXmp.Properties(Png(), MadeWith.Namespace)), "a picture that says nothing has no record");
    }

    [TestMethod]
    public void WhatALaterVersionWrote_IsKeptThroughAnOlderAppsRewrite_AndAnotherAppsXmp_IsMergedNotReplaced()
    {
        var packet = XmpProperties.Written(null, DublinCore, "dc", [new("title", ["Kite"])], new HashSet<string>());
        packet = XmpProperties.Written(packet, MadeWith.Namespace, MadeWith.Prefix,
                                       Record.Properties().Append(new("Upscaled", ["2x"])), MadeWith.Lists);

        var read = MadeWith.FromProperties(XmpProperties.Read(packet, MadeWith.Namespace))!;
        Assert.AreEqual("2x", read.Kept["Upscaled"].Single(), "a property this version does not know is kept");

        var rewritten = XmpProperties.Written(packet, MadeWith.Namespace, MadeWith.Prefix, (read with { Seed = 8 }).Properties(), MadeWith.Lists);
        var properties = XmpProperties.Read(rewritten, MadeWith.Namespace);
        Assert.AreEqual(("8", "2x"), (properties["Seed"].Single(), properties["Upscaled"].Single()), "written back, the unknown with it");
        Assert.AreEqual("Kite", XmpProperties.Read(rewritten, DublinCore)["title"].Single(), "another namespace's properties stay");
    }

    private static byte[] Png() => PngEncoder.EncodeRgb(new byte[2 * 2 * 3], 2, 2);

    /// <summary>A JPEG's frame as far as metadata goes: its start, a JFIF header, a scan and its end.</summary>
    private static byte[] Jpeg() =>
    [
        0xFF, 0xD8,
        0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0, 1, 1, 0, 0, 1, 0, 1, 0, 0,
        0xFF, 0xDA, 0x00, 0x08, 1, 1, 0, 0, 0x3F, 0,
        0x12, 0x34, 0x56,
        0xFF, 0xD9,
    ];

    /// <summary>A simple lossless WebP: its RIFF header and one VP8L bitstream, 2 × 2.</summary>
    private static byte[] Webp() =>
    [
        (byte)'R', (byte)'I', (byte)'F', (byte)'F', 18, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P',
        (byte)'V', (byte)'P', (byte)'8', (byte)'L', 5, 0, 0, 0, 0x2F, 0x01, 0x40, 0x00, 0x00, 0,
    ];
}
