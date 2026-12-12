using System.IO;
using System.IO.Compression;
using System.Text;

using Nexaflow.Features.Writing.Odt;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Writing.Odt;

/// <summary>
/// The text an OpenDocument package is read as: its styles part, its content part, then its settings part, each parted back out as it was
/// written; the settings saved back with the package and carried through a flat document; and nothing they say read as the document's words.
/// </summary>
[TestClass]
[CoversNode("writing-odt")]
public class OdtPackagePartsTests
{
    private const string Settings =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-settings xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" "
        + "xmlns:config=\"urn:oasis:names:tc:opendocument:xmlns:config:1.0\" office:version=\"1.3\"><office:settings>"
        + "<config:config-item-set config:name=\"ooo:configuration-settings\">"
        + "<config:config-item config:name=\"PrinterName\" config:type=\"string\">Zanzibar</config:config-item>"
        + "<config:config-item config:name=\"ShowRedlineChanges\" config:type=\"boolean\">false</config:config-item>"
        + "</config:config-item-set></office:settings></office:document-settings>";

    private string _folder = "";

    [TestInitialize]
    public void Setup() => _folder = TestTemp.CreateSubdirectory("nexaflow-odt-parts-").FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    /// <summary>A package of the sample's styles and content, and <see cref="Settings"/>.</summary>
    private static byte[] Package()
    {
        using var packed = new MemoryStream();
        using (var zip = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, said) in new[] { (OdtPackage.MimeType, OdtPackage.TextType), (OdtPackage.Styles, OdtTexts.Styles), (OdtPackage.Content, OdtTexts.Content), (OdtPackage.Settings, Settings) })
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(said));
            }
        }

        return packed.ToArray();
    }

    [TestMethod]
    public void APackagesSettings_AreReadAfterItsContent_AndPartedBackOutAsWritten()
    {
        var text = OdtPackage.Read(Package())!;

        Assert.AreEqual(OdtTexts.Styles + OdtTexts.Content + Settings, text, "styles, content, then settings");

        var parts = OdtPackage.Parts(text);
        Assert.AreEqual(OdtTexts.Styles, parts.Styles);
        Assert.AreEqual(OdtTexts.Content, parts.Content);
        Assert.AreEqual(Settings, parts.Settings);
        Assert.IsTrue(OdtWritingFormat.Opens(text));
    }

    [TestMethod]
    public void WhatTheSettingsSay_IsNotReadAsTheDocumentsWords()
    {
        var words = OdtParser.Text(OdtPackage.Read(Package()));

        Assert.IsFalse(words.Contains("Zanzibar", StringComparison.Ordinal), words);
    }

    [TestMethod]
    public async Task ASave_WritesTheSettingsBack_AsTheTextHoldsThem()
    {
        var package = Path.Combine(_folder, "report.odt");
        await File.WriteAllBytesAsync(package, Package());
        var unpacked = Path.Combine(_folder, "unpacked");

        var text = await OdtPackage.UnpackAsync(VirtualFileSystem.Instance, package, unpacked);
        await OdtPackage.PackAsync(VirtualFileSystem.Instance, text.Replace(">false<", ">true<", StringComparison.Ordinal), unpacked, package);

        using var zip = ZipFile.OpenRead(package);
        using var reader = new StreamReader(zip.GetEntry(OdtPackage.Settings)!.Open(), Encoding.UTF8);
        StringAssert.Contains(await reader.ReadToEndAsync(), ">true</config:config-item>");
    }

    [TestMethod]
    public async Task AFlatDocument_HoldsTheSettings_AndGivesThemBackAfterItsContent()
    {
        var flat = await OdtFlat.FlattenAsync(VirtualFileSystem.Instance, OdtPackage.Read(Package())!, folder: null);
        StringAssert.Contains(flat, "Zanzibar", "the settings written into the flat document");

        var text = await OdtFlat.UnflattenAsync(VirtualFileSystem.Instance, flat, Path.Combine(_folder, "parted"), OdtPackage.TextType);
        StringAssert.Contains(OdtPackage.Parts(text).Settings ?? string.Empty, "Zanzibar", "and read back as the text's settings part");
    }
}
