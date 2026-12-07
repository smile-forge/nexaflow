using Nexaflow.IO.Common;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Xml;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Svg.Loaders;
using Nexaflow.Features.Svg.Models;
using Nexaflow.Features.Svg.ViewModels;
using Nexaflow.Tests.Fixtures;
using SkiaSharp;

namespace Nexaflow.Tests.Features.Svg;

/// <summary>
/// The SVG feature makes an <c>.svg</c>/<c>.svgz</c> file into <see cref="SvgArtwork"/> — a Skia picture recorded by Svg.Skia off the UI
/// thread — reports its dimensions/viewBox/element count, keeps untrusted files from reaching outside themselves, and surfaces a couple
/// of read-only AI tools. These headless tests cover the loader (plain + gzipped), what the artwork draws, the hold that keeps a picture
/// alive under a frame still drawing it, and the view-model's load/gating/error contract; the page itself is drawn in Tests.Shell.
/// </summary>
[TestClass]
public class SvgTests
{
    private static string Sample(string name) => Path.Combine(TestSampleData.Path("svg"), name);

    private static SvgArtwork Load(string svg) => new SvgLoader().Load(Encoding.UTF8.GetBytes(svg));

    /// <summary>The artwork as the assistant would see it, decoded back into pixels.</summary>
    private static SKBitmap Rendered(SvgArtwork artwork, int longestSide)
    {
        var png = artwork.ToPng(longestSide);
        Assert.IsNotNull(png, "the artwork renders");
        return SKBitmap.Decode(png);
    }

    private static bool Near(SKColor actual, SKColor expected, int tolerance = 12) =>
        Math.Abs(actual.Red - expected.Red) <= tolerance &&
        Math.Abs(actual.Green - expected.Green) <= tolerance &&
        Math.Abs(actual.Blue - expected.Blue) <= tolerance;

    private static string Png(SKColor color)
    {
        using var bitmap = new SKBitmap(8, 8);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(data.ToArray());
    }

    [TestMethod]
    [CoversNode("svg-loader")]
    public void Loader_ReadsSvg_ProducesArtworkAndMetadata()
    {
        using var loaded = new SvgLoader().Load(File.ReadAllBytes(Sample("sample.svg")));

        Assert.IsFalse(loaded.IsEmpty, "renders to a non-empty extent");
        Assert.AreEqual(120, loaded.Width, 0.5);
        Assert.AreEqual(120, loaded.Height, 0.5);
        Assert.AreEqual("120", loaded.DeclaredWidth);
        Assert.AreEqual("120", loaded.DeclaredHeight);
        Assert.AreEqual("0 0 120 120", loaded.ViewBox);
        Assert.AreEqual(3, loaded.ElementCount, "rect + circle + path");
    }

    [TestMethod]
    [CoversNode("svg-loader")]
    public void Loader_ReadsGzippedSvgz_SameAsSvg()
    {
        using var loaded = new SvgLoader().Load(File.ReadAllBytes(Sample("sample.svgz")));

        Assert.IsFalse(loaded.IsEmpty, "gzip decodes and renders");
        Assert.AreEqual("0 0 120 120", loaded.ViewBox);
        Assert.AreEqual(3, loaded.ElementCount);
    }

    [TestMethod]
    [CoversNode("svg-loader")]
    public void TheArtwork_DrawsWhatTheFileSays()
    {
        using var loaded = new SvgLoader().Load(File.ReadAllBytes(Sample("sample.svg")));
        using var pixels = Rendered(loaded, 120);

        Assert.AreEqual(120, pixels.Width);
        Assert.IsTrue(Near(pixels.GetPixel(5, 5), new SKColor(0x1e, 0x88, 0xe5)), "the blue square behind everything");
        Assert.IsTrue(Near(pixels.GetPixel(60, 24), new SKColor(0xff, 0xca, 0x28)), "the yellow circle over it");
        Assert.IsTrue(Near(pixels.GetPixel(60, 70), new SKColor(0xe5, 0x39, 0x35)), "the red triangle on top");
    }

    [TestMethod]
    [CoversNode("svg-loader")]
    public void AnImageInTheFile_IsDrawn_ButOneElsewhereOnDisk_IsNeverRead()
    {
        // A file the SVG names by path is someone else's file: an untrusted drawing must not be able to show it (or, on a share, make the
        // viewer reach for it). A picture carried inside the file as a data: URL is the drawing's own and is drawn.
        var outside = Path.Combine(TestTemp.Root, $"svgoutside_{Guid.NewGuid():N}.png");
        File.WriteAllBytes(outside, Convert.FromBase64String(Png(SKColors.Red)));
        try
        {
            using var loaded = Load($"""
                <svg xmlns="http://www.w3.org/2000/svg" xmlns:xlink="http://www.w3.org/1999/xlink" width="100" height="50">
                  <image x="0" y="0" width="50" height="50" xlink:href="{new Uri(outside).AbsoluteUri}"/>
                  <image x="50" y="0" width="50" height="50" xlink:href="data:image/png;base64,{Png(SKColors.Lime)}"/>
                </svg>
                """);
            using var pixels = Rendered(loaded, 100);

            var refused = pixels.GetPixel(25, 25);
            Assert.IsFalse(Near(refused, SKColors.Red, 60), "the picture on disk was not read");
            Assert.IsTrue(refused.Red == refused.Green && refused.Green == refused.Blue && refused.Red < 0xF0,
                $"a grey box marks where it would be, rather than nothing ({refused})");
            Assert.IsTrue(Near(pixels.GetPixel(75, 25), SKColors.Lime), "the picture in the file was drawn");
        }
        finally { try { File.Delete(outside); } catch { } }
    }

    [TestMethod]
    [CoversNode("svg-loader")]
    public void AnExternalEntity_IsNeverResolved()
    {
        var secret = Path.Combine(TestTemp.Root, $"svgsecret_{Guid.NewGuid():N}.txt");
        File.WriteAllText(secret, "secret");
        try
        {
            Assert.ThrowsExactly<XmlException>(() => Load($"""
                <!DOCTYPE svg [ <!ENTITY leak SYSTEM "{new Uri(secret).AbsoluteUri}"> ]>
                <svg xmlns="http://www.w3.org/2000/svg" width="10" height="10"><text>&leak;</text></svg>
                """), "the DTD is skipped, so the entity is undeclared and the file is refused rather than read");
        }
        finally { try { File.Delete(secret); } catch { } }
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("svg-canvas")]
    public void AnArtworkLetGoWhileHeld_StillDrawsForTheHolder_ThenGoes()
    {
        // The compositor plays the picture back from a frame recorded earlier; a page closing under that frame must not free it.
        var loaded = new SvgLoader().Load(File.ReadAllBytes(Sample("sample.svg")));
        var hold = loaded.Hold();
        Assert.IsNotNull(hold);

        loaded.Dispose();
        Assert.IsNull(loaded.Hold(), "nothing new may take it once it is let go");

        using (var surface = SKSurface.Create(new SKImageInfo(120, 120)))
        {
            hold.Draw(surface.Canvas);
            using var snapshot = surface.Snapshot();
            using var drawn = SKBitmap.FromImage(snapshot);
            Assert.IsTrue(Near(drawn.GetPixel(5, 5), new SKColor(0x1e, 0x88, 0xe5)), "the holder still draws it");
        }

        hold.Dispose();
        hold.Dispose();   // a second release is no release
        Assert.IsNull(loaded.ToPng(64), "and once the last hold ends the picture is gone");
    }

    [TestMethod]
    [CoversNode("svg-load-gate")]
    public void GetContext_GatedUntilLoaded()
    {
        using var vm = new SvgViewModel(Sample("sample.svg"), VirtualFileSystem.Instance);
        Assert.IsFalse(vm.IsContextReady, "context is gated until the SVG has loaded");
        StringAssert.Contains(vm.GetContext(), "still loading");
    }

    [TestMethod]
    [CoversNode("svg-canvas")]
    [CoversNode("svg-ai-context")]
    public async Task ViewModel_Loads_ExposesContextAndTools()
    {
        using var vm = new SvgViewModel(Sample("sample.svg"), VirtualFileSystem.Instance);

        await vm.LoadAsync();

        Assert.IsTrue(vm.IsLoaded);
        Assert.IsTrue(vm.IsContextReady);
        Assert.IsFalse(vm.HasError, vm.ErrorMessage);
        Assert.IsNotNull(vm.Artwork);
        Assert.AreEqual("120 × 120", vm.DimensionsText);
        Assert.IsTrue(vm.HasViewBox);
        Assert.AreEqual(3, vm.ElementCount);
        StringAssert.Contains(vm.GetContext(), "SVG image");

        var toolNames = vm.GetClientTools().Select(t => t.Name).ToList();
        CollectionAssert.IsSubsetOf(new[] { "render_svg_image", "get_svg_info" }, toolNames);
    }

    [TestMethod]
    [CoversNode("svg-error-overlay")]
    public async Task LoadAsync_MissingFile_SetsErrorButReleasesGate()
    {
        using var vm = new SvgViewModel(Path.Combine(TestSampleData.Path("svg"), "does-not-exist.svg"), VirtualFileSystem.Instance);

        await vm.LoadAsync();

        Assert.IsTrue(vm.IsLoaded, "the AI send gate is released even on failure");
        Assert.IsTrue(vm.IsContextReady);
        Assert.IsTrue(vm.HasError);
        StringAssert.Contains(vm.GetContext(), "failed to load");
    }

    [TestMethod]
    [CoversNode("svg-ai-act")]
    [CoversNode("svg-ai-act-get-svg-info")]
    public async Task GetSvgInfo_Tool_ReportsDimensions()
    {
        using var vm = new SvgViewModel(Sample("sample.svg"), VirtualFileSystem.Instance);
        await vm.LoadAsync();

        var info = vm.GetClientTools().Single(t => t.Name == "get_svg_info");
        var result = await info.InvokeAsync(new JsonObject(), default);

        Assert.IsTrue(result.Success);
        StringAssert.Contains(result.ModelText, "120 × 120");
    }

    [TestMethod]
    [CoversNode("svg-ai-act")]
    [CoversNode("svg-ai-act-render-svg-image")]
    public async Task RenderTool_FailsGracefully_BeforeLoad()
    {
        using var vm = new SvgViewModel(Sample("sample.svg"), VirtualFileSystem.Instance); // not loaded → no artwork
        var render = vm.GetClientTools().Single(t => t.Name == "render_svg_image");

        var result = await render.InvokeAsync(new JsonObject(), default);

        Assert.IsFalse(result.Success, "render reports a friendly error when nothing is loaded yet");
    }

    [TestMethod]
    [CoversNode("svg-ai-act-render-svg-image")]
    public async Task RenderTool_ShowsTheArtwork_ScaledToAThousandPixelsOnItsLongSide()
    {
        using var vm = new SvgViewModel(Sample("sample.svg"), VirtualFileSystem.Instance);
        await vm.LoadAsync();
        var render = vm.GetClientTools().Single(t => t.Name == "render_svg_image");

        var result = await render.InvokeAsync(new JsonObject(), default);

        Assert.IsTrue(result.Success, result.ModelText);
        var image = result.Images!.Single();
        Assert.AreEqual("image/png", image.MimeType);
        using var pixels = SKBitmap.Decode(image.Bytes);
        Assert.AreEqual(1024, pixels.Width, "a 120px icon is shown big enough to see");
        Assert.AreEqual(1024, pixels.Height);
    }
}
