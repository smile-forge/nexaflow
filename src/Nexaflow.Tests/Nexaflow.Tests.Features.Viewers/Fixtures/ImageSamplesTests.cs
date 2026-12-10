using System.IO;
using Windows.Graphics.Imaging;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Fixtures;

/// <summary>
/// Verifies the generated image fixtures materialise and decode as real images — so the image
/// viewer's manual testing (and the UI <see cref="SampleFileViewerTests"/>) always has a folder
/// of openable pictures. Unit-category: decodes the bytes, no window required.
/// </summary>
[TestClass]
[NoCoverage("sample-file corpus")]
public class ImageSamplesTests
{
    [TestMethod]
    [TestCategory("Unit")]
    public void ImageSamples_AreGenerated_AndDecode()
    {
        var files = TestSampleData.Files("images");

        // More than the carousel's 20-dot window so the paged indicator is exercisable.
        Assert.IsTrue(files.Count > 20, $"expected >20 image samples, got {files.Count}.");

        foreach (var path in files)
        {
            Assert.IsTrue(File.Exists(path), $"sample not generated: {path}");

            // Decoded whole by Windows' own codecs, which read every format the samples are written in.
            var (width, height) = Task.Run(async () =>
            {
                using var file = File.OpenRead(path);
                var decoder = await BitmapDecoder.CreateAsync(file.AsRandomAccessStream());
                await decoder.GetPixelDataAsync();
                return (decoder.PixelWidth, decoder.PixelHeight);
            }).GetAwaiter().GetResult();
            Assert.IsTrue(width > 0 && height > 0, $"did not decode as an image: {path}");
        }
    }
}
