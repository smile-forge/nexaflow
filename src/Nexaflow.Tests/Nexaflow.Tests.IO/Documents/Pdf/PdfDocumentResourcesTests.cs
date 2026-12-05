using System.Text;
using System.Text.RegularExpressions;
using Nexaflow.IO.Documents.Pdf;
using Nexaflow.IO.Documents.Pdf.Resources;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Markdown.Pdf.Drawing;
using Nexaflow.Tests.Fixtures;
using UglyToad.PdfPig;

namespace Nexaflow.Tests.IO.Documents.Pdf;

/// <summary>
/// What a document's pages are drawn with, served to the engine from the document they were read out of: its fonts' glyphs, its
/// pictures decoded in the background, its colours out of the spaces it names them in, its shadings sampled — enough that the
/// engine's pdf language, given nothing but the document's text and these, draws the words the document says.
/// </summary>
[TestClass]
[CoversNode("pdf-document-ast")]
public class PdfDocumentResourcesTests
{
    [TestMethod]
    public void AFontsGlyph_HasItsOutline_ItsAdvance_AndWhatItSays()
    {
        using var document = Built("BT /F1 12 Tf (A) Tj ET", "/Font << /F1 5 0 R >>",
            "5 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n");
        var font = ReadAsText(document).Font("5 0 R");

        Assert.IsNotNull(font, "the font is read");
        Assert.AreEqual(1, font.Code("A"u8, out var code), "a simple font reads a byte a code");

        var glyph = font.Glyph(code);
        Assert.IsNotNull(glyph.Outline, "a letter the document names its font for is drawn, by an installed face where it carries none");
        Assert.IsFalse(glyph.Outline.IsEmpty);
        Assert.IsTrue(glyph.Advance > 0, "it moves the pen");
        Assert.AreEqual("A", glyph.Text);
    }

    [TestMethod]
    public void APicture_ArrivesDecoded_AtItsSize()
    {
        using var document = Opened("image-only.pdf");
        var text = PdfAsText.Read(document, default).Text;
        var (key, said) = Pictures(text).First();
        var width = int.Parse(Regex.Match(said, @"/Width (\d+)").Groups[1].Value);
        var height = int.Parse(Regex.Match(said, @"/Height (\d+)").Groups[1].Value);

        var resources = PdfDocumentResources.Of(document);
        resources.Reading(PdfObjects.Of(ContentDocument.Of(text)));
        using var arrived = new ManualResetEventSlim();
        resources.Arrived += (_, _) => arrived.Set();

        Assert.IsNull(resources.Picture(key, resources.PicturesArrived), "a picture never keeps a page waiting: it is decoded in the background");
        Assert.IsTrue(arrived.Wait(TimeSpan.FromSeconds(30)), "and says when it is ready");

        var picture = resources.Picture(key, resources.PicturesArrived);
        Assert.IsNotNull(picture);
        Assert.AreEqual(width, picture.Pixels.Across);
        Assert.AreEqual(height, picture.Pixels.Down);
        Assert.IsFalse(picture.Stencil);
    }

    [TestMethod]
    public void ColoursInCmyk_InAnIndex_AndThroughAProfile_AreTheScreensColours()
    {
        var profilePath = Path.Combine(Environment.SystemDirectory, "spool", "drivers", "color", "sRGB Color Space Profile.icm");
        if (!File.Exists(profilePath)) Assert.Inconclusive("Windows' sRGB profile is not installed.");

        var profile = Encoding.Latin1.GetString(File.ReadAllBytes(profilePath));
        using var document = Built("", "/ColorSpace << /P [/ICCBased 6 0 R] >>",
            $"6 0 obj\n<< /N 3 /Length {profile.Length} >>\nstream\n{profile}\nendstream\nendobj\n");
        var resources = ReadAsText(document);

        var cyan = resources.Colour("/DeviceCMYK", [1, 0, 0, 0]);
        Assert.IsTrue(cyan.B > 150 && cyan.R < 100, $"cyan ink is blue-green on the screen, not {cyan}");

        Assert.AreEqual(LayoutColor.Of(0, 255, 0), resources.Colour("[/Indexed /DeviceRGB 1 <FF000000FF00>]", [1]), "an index names its table's colour");

        var red = resources.Colour("[/ICCBased 6 0 R]", [1, 0, 0]);
        Assert.IsTrue(red.R > 230 && red.G < 40 && red.B < 40, $"sRGB's red through its own profile is red, not {red}");
    }

    [TestMethod]
    public void AnAxialShading_IsSampledIntoStops()
    {
        using var document = Built("", "", "");
        var smooth = ReadAsText(document).Shading(
            "<< /ShadingType 2 /ColorSpace /DeviceRGB /Coords [0 0 100 0] "
            + "/Function << /FunctionType 2 /Domain [0 1] /C0 [1 0 0] /C1 [0 0 1] /N 1 >> /Extend [true false] >>");

        Assert.IsNotNull(smooth);
        Assert.AreEqual(PdfSmoothKind.Axial, smooth.Kind);
        CollectionAssert.AreEqual(new double[] { 0, 0, 100, 0 }, smooth.Coordinates.ToArray());
        Assert.IsTrue(smooth.Stops.Count >= 2);
        Assert.AreEqual(LayoutColor.Of(255, 0, 0), smooth.Stops[0].Colour, "red at the start");
        Assert.AreEqual(LayoutColor.Of(0, 0, 255), smooth.Stops[^1].Colour, "blue at the end");
        Assert.IsTrue(smooth.ExtendStart);
        Assert.IsFalse(smooth.ExtendEnd);
    }

    [TestMethod]
    public void ASoftMasksTransfer_IsWhatItsFunctionMakesOfEachLevel()
    {
        using var document = Built("", "/XObject << /G 6 0 R >>", "6 0 obj\n<< /Type /XObject /Subtype /Form /BBox [0 0 1 1] /Length 0 >>\nstream\n\nendstream\nendobj\n");
        var levels = ReadAsText(document).Transfer(
            "<< /Type /Mask /S /Luminosity /G 6 0 R /TR << /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >> >>");

        Assert.IsNotNull(levels, "the mask is read as a page's graphics state sets it");
        Assert.AreEqual(256, levels.Length);
        Assert.AreEqual(255, levels[0], "{1 exch sub}: black shows");
        Assert.AreEqual(0, levels[255], "and white hides");
    }

    [TestMethod]
    public void AnObjectEditedInTheText_IsWhatTheResourcesReadFromThen()
    {
        using var document = Built("", "/ColorSpace << /CS0 6 0 R >>", "6 0 obj\n[/Indexed /DeviceRGB 0 <FF0000>]\nendobj\n");
        var text = PdfAsText.Read(document, default).Text;
        var resources = PdfDocumentResources.Of(document);
        resources.Reading(PdfObjects.Of(ContentDocument.Of(text)));
        Assert.AreEqual(LayoutColor.Of(255, 0, 0), resources.Colour("6 0 R", [0]), "the space as the document writes it");

        resources.Reading(PdfObjects.Of(ContentDocument.Of(text.Replace("<FF0000>", "<0000FF>", StringComparison.Ordinal))));

        Assert.AreEqual(LayoutColor.Of(0, 0, 255), resources.Colour("6 0 R", [0]), "and as its text says once that is edited");
    }

    [TestMethod]
    public void ADocumentsText_DrawnWithItsResources_SaysTheWordsTheDocumentSays()
    {
        using var document = Opened("text.pdf");
        var words = document.GetPage(1).GetWords().Select(static word => word.Text).Where(static word => word.Length > 3).Take(5).ToList();
        Assert.IsTrue(words.Count > 0, "the sample has words");

        var text = PdfAsText.Read(document, default).Text;
        var painted = new PdfPainted(PdfDocumentResources.Of(document), PdfObjects.Of(ContentDocument.Of(text))).Run(PdfParser.Parse(text));
        var drawn = DrawnText.Of(painted).Text;

        foreach (var word in words) StringAssert.Contains(drawn, word);
    }

    [TestMethod]
    public async Task APageDrawnWhole_IsDrawnWithThePicturesItDraws_OnceTheyAreDecoded()
    {
        using var document = Opened("image-only.pdf");
        var text = PdfAsText.Read(document, default).Text;
        var (key, said) = Pictures(text).First();
        var width = int.Parse(Regex.Match(said, @"/Width (\d+)").Groups[1].Value);

        var (pictures, waiting) = await DrawnWholeAsync(text, PdfDocumentResources.Of(document)).WaitAsync(TimeSpan.FromSeconds(30));

        var picture = pictures.First(placed => key.StartsWith($"{placed.Image} ", StringComparison.Ordinal));
        Assert.AreEqual(width, picture.Picture.Pixels.Across, "decoded at its size");
        Assert.IsFalse(waiting, "drawn again with them, the page waits for nothing");
    }

    [TestMethod]
    public async Task APictureThatCannotBeDecoded_KeepsNoPageWaiting()
    {
        using var document = Built("q 200 0 0 200 0 0 cm /Im Do Q", "/XObject << /Im 5 0 R >>",
            "5 0 obj\n<< /Type /XObject /Subtype /Image /Width 2 /Height 2 /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length 4 >>\n"
            + "stream\nnope\nendstream\nendobj\n");

        var (pictures, _) = await DrawnWholeAsync(PdfAsText.Read(document, default).Text, PdfDocumentResources.Of(document)).WaitAsync(TimeSpan.FromSeconds(30));

        Assert.AreEqual(0, pictures.Count, "found unreadable, the page is drawn whole without it");
    }

    /// <summary>
    /// The pictures the first page of <paramref name="text"/> draws, the pdf language's stage run on its own as a stage's test runs it — and run
    /// again, as the engine runs it, while a picture it was drawn without arrives from <paramref name="resources"/> — and whether the page still
    /// waits for one (<see cref="ContentLanguage.Unsettled"/>).
    /// </summary>
    private static async Task<(IReadOnlyList<PdfPlacedPicture> Pictures, bool Waiting)> DrawnWholeAsync(string text, IPdfResources resources)
    {
        var document = ContentDocument.Of(text);
        var pdf = ContentLanguages.For(PdfParser.Language) ?? throw new InvalidOperationException("PDF is a language Nexaflow reads.");

        while (true)
        {
            var arrived = resources.PicturesArrived;
            var drawn = new PdfPainted(resources, PdfObjects.Of(document)).Run(PdfParser.Parse(text));
            var waiting = pdf.Unsettled?.Invoke(drawn) == true;

            if (waiting)
            {
                await resources.SettledAsync(CancellationToken.None);
                if (resources.PicturesArrived != arrived) continue;
            }

            return (PdfPlacedPicture.On(ContentReading.Of(drawn, 0, document).Root), waiting);
        }
    }

    // ── Documents ───────────────────────────────────────────────────────────

    /// <summary>The resources of <paramref name="document"/>, reading it as its text says it.</summary>
    private static PdfDocumentResources ReadAsText(PdfDocument document)
    {
        var resources = PdfDocumentResources.Of(document);
        resources.Reading(PdfObjects.Of(ContentDocument.Of(PdfAsText.Read(document, default).Text)));
        return resources;
    }

    private static PdfDocument Opened(string sample)
    {
        var document = PdfOpening.TryOpen(File.OpenRead(TestSampleData.Path("pdf", sample)), default);
        Assert.IsNotNull(document, $"{sample} should open");
        return document;
    }

    /// <summary>
    /// A one-page document drawing <paramref name="content"/> with <paramref name="resources"/>, and <paramref name="objects"/> after
    /// its four of its own, each written <c>N 0 obj … endobj</c> — its cross-reference table worked out from where each one lands.
    /// </summary>
    private static PdfDocument Built(string content, string resources, string objects)
    {
        var written = new List<string>
        {
            "1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n",
            "2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n",
            $"3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 200] /Resources << {resources} >> /Contents 4 0 R >>\nendobj\n",
            $"4 0 obj\n<< /Length {content.Length} >>\nstream\n{content}\nendstream\nendobj\n",
        };
        if (objects.Length > 0) written.Add(objects);

        var file = new StringBuilder("%PDF-1.7\n");
        var at = new SortedDictionary<int, int>();
        foreach (var item in written)
        {
            at[int.Parse(item[..item.IndexOf(' ')])] = file.Length;
            file.Append(item);
        }

        var table = file.Length;
        var size = at.Keys.Max() + 1;
        file.Append($"xref\n0 {size}\n0000000000 65535 f \n");
        for (var number = 1; number < size; number++)
            file.Append(at.TryGetValue(number, out var offset) ? $"{offset:D10} 00000 n \n" : "0000000000 65535 f \n");
        file.Append($"trailer\n<< /Size {size} /Root 1 0 R >>\nstartxref\n{table}\n%%EOF\n");

        var document = PdfOpening.TryOpen(new MemoryStream(Encoding.Latin1.GetBytes(file.ToString())), default);
        Assert.IsNotNull(document, "the built document should open");
        return document;
    }

    /// <summary>Every picture written into the document's text: how a page names it, and what its dictionary says.</summary>
    private static IEnumerable<(string Key, string Said)> Pictures(string text)
    {
        foreach (Match found in Regex.Matches(text, @"(?m)^(\d+) (\d+) obj\n"))
        {
            var from = found.Index + found.Length;
            var said = text[from..text.IndexOf("\nendobj", from, StringComparison.Ordinal)];
            if (said.Contains("/Subtype /Image", StringComparison.Ordinal))
                yield return ($"{found.Groups[1].Value} {found.Groups[2].Value} R", said);
        }
    }
}
