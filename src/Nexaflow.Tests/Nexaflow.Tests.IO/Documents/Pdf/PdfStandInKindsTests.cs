using Nexaflow.IO.Documents.Pdf.Resources;
using Nexaflow.Tests.Fixtures;
using UglyToad.PdfPig.PdfFonts;

namespace Nexaflow.Tests.IO.Documents.Pdf;

/// <summary>
/// The kind of installed face that stands in for a font a document names without carrying it: fixed pitch or serif as its
/// descriptor's flags say, or as its name does where they say neither.
/// </summary>
[TestClass]
[CoversNode("pdf-render")]
public class PdfStandInKindsTests
{
    [TestMethod]
    public void AFontsKind_IsWhatItsDescriptorSays_OrItsName()
    {
        Assert.AreEqual(PdfStandInKind.Serif, PdfStandInKinds.Of(FontDescriptorFlags.Serif | FontDescriptorFlags.NonSymbolic, "Melior"));
        Assert.AreEqual(PdfStandInKind.Fixed, PdfStandInKinds.Of(FontDescriptorFlags.FixedPitch | FontDescriptorFlags.Serif, "Melior"),
            "a fixed-pitch serif is fixed pitch first");
        Assert.AreEqual(PdfStandInKind.Sans, PdfStandInKinds.Of(FontDescriptorFlags.NonSymbolic, "Melior"));
        Assert.AreEqual(PdfStandInKind.Serif, PdfStandInKinds.Of(null, "AGaramondPro-Regular"), "with no descriptor, its name says");
        Assert.AreEqual(PdfStandInKind.Fixed, PdfStandInKinds.Of(FontDescriptorFlags.NonSymbolic, "SourceCodeMono"),
            "a name saying fixed pitch is enough");
    }
}
