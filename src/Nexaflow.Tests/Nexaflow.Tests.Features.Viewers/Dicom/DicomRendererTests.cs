using Nexaflow.IO.Common;
using System.IO;

using Nexaflow.Features.Dicom.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Dicom;

/// <summary>
/// The rendering pipeline: fo-dicom's core RawImage → a BGRA32 <see cref="Nexaflow.Features.Dicom.Models.DicomFrame"/>, with the
/// right dimensions, frame count and a window/level that actually changes pixels.
/// </summary>
[TestClass]
[CoversNode("dicom")]
public class DicomRendererTests
{
    private static string SampleDcm => TestSampleData.Path("dicom", "ct.dcm");

    private string _tmp = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _tmp = Path.Combine(TestTemp.Root, "nexa-dicom-render-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_tmp, recursive: true); } catch { }
    }

    [TestMethod]
    [CoversNode("dicom-frame-render")]
    public async Task Render_SingleFrame_ProducesBgra32Bitmap_OfExpectedSize()
    {
        var r = await DicomRenderer.OpenAsync(new DicomIo(VirtualFileSystem.Instance), SampleDcm);
        Assert.AreEqual(1, r.Frames);
        Assert.AreEqual(4, r.Width);
        Assert.AreEqual(4, r.Height);

        var frame = r.Render(0);
        Assert.AreEqual(4, frame.Width);
        Assert.AreEqual(4, frame.Height);
        Assert.AreEqual(4 * 4 * 4, frame.Bgra.Length, "four bytes a pixel, blue, green, red and alpha");
    }

    [TestMethod]
    [CoversNode("dicom-window-level")]
    public async Task ChangingWindow_ChangesRenderedPixels()
    {
        var r = await DicomRenderer.OpenAsync(new DicomIo(VirtualFileSystem.Instance), SampleDcm);

        r.WindowWidth = 256; r.WindowCenter = 128;
        var wide = r.Render(0).Bgra;

        r.WindowWidth = 20; r.WindowCenter = 128;   // a much narrower window remaps contrast
        var narrow = r.Render(0).Bgra;

        CollectionAssert.AreNotEqual(wide, narrow, "narrowing the window should change the pixels");
    }

    [TestMethod]
    [CoversNode("dicom-invert")]
    public async Task Invert_ProducesPhotographicNegative_NotSolidWhite()
    {
        var r = await DicomRenderer.OpenAsync(new DicomIo(VirtualFileSystem.Instance), SampleDcm);
        r.Invert = false;
        r.WindowWidth = 256; r.WindowCenter = 128;
        var normal = r.Render(0).Bgra;

        r.Invert = true;
        var inverted = r.Render(0).Bgra;

        // Every colour channel must be the negative of normal (alpha untouched) — not washed to 255.
        for (var i = 0; i + 3 < normal.Length; i += 4)
            for (var c = 0; c < 3; c++)
                Assert.AreEqual(255 - normal[i + c], inverted[i + c], $"channel {c} at {i} must invert");
    }

    [TestMethod]
    [CoversNode("dicom-cine-slider")]
    public async Task MultiFrame_ReportsFrameCount_AndRendersEachFrame()
    {
        var path = DicomTestFiles.WriteImage(_tmp, "cine.dcm", "PX", "C^D", "1.7.1", "1.7.1.1", "1.7.1.1.1", frames: 3);
        var r = await DicomRenderer.OpenAsync(new DicomIo(VirtualFileSystem.Instance), path);

        Assert.AreEqual(3, r.Frames);
        // Frames are solid greys 30/90/150 stored; with CT rescale (−1024) they sit near −994/−934/−874 HU,
        // so window over that range to tell them apart.
        r.WindowCenter = -934; r.WindowWidth = 300;
        var f0 = r.Render(0).Bgra;
        var f1 = r.Render(1).Bgra;
        Assert.AreEqual(f0.Length, f1.Length);
        CollectionAssert.AreNotEqual(f0, f1, "different frames carry different pixels");
    }
}
