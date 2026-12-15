using System.IO;
using System.IO.Compression;
using System.Text;

using Nexaflow.Features.Writing.Odt;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Markdown.Editing;
using Nexaflow.IO.Documents.Writing;

namespace Nexaflow.Tests.Features.Writing.Odt;

/// <summary>
/// The text an OpenDocument package is read as: its styles part, its content part, then its settings part, each parted back out as it was
/// written; the settings saved back with the package and carried through a flat document; and nothing they say read as the document's words.
/// A package protected by a password is refused, a part written cut short keeps to itself, a part declaring its document type is written
/// flat, and a form's image control keeps its picture through a flat document and back.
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
        Assert.IsTrue(OdtWritingFormat.Opens(ContentDocument.Of(text)));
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

        var opened = await OdtPackage.UnpackAsync(VirtualFileSystem.Instance, package, unpacked);
        var edited = ContentDocument.Of(opened.Document.ToString().Replace(">false<", ">true<", StringComparison.Ordinal));
        await OdtPackage.PackAsync(VirtualFileSystem.Instance, edited, opened.Parts, opened.Folder, package);

        using var zip = ZipFile.OpenRead(package);
        using var reader = new StreamReader(zip.GetEntry(OdtPackage.Settings)!.Open(), Encoding.UTF8);
        StringAssert.Contains(await reader.ReadToEndAsync(), ">true</config:config-item>");
    }

    [TestMethod]
    public async Task SavedAsOpened_EveryEntryIsTheBytesItWas_WhatThePackageIsFirstAndStored()
    {
        var package = Path.Combine(_folder, "report.odt");
        await File.WriteAllBytesAsync(package, Package());

        var opened = await OdtPackage.UnpackAsync(VirtualFileSystem.Instance, package, Path.Combine(_folder, "draft"));
        Assert.AreEqual(package, opened.Folder, "what the document names is read from inside the package");

        var saved = Path.Combine(_folder, "saved.odt");
        await OdtPackage.PackAsync(VirtualFileSystem.Instance, opened.Document, opened.Parts, opened.Folder, saved);

        using var was = ZipFile.OpenRead(package);
        using var now = ZipFile.OpenRead(saved);
        Assert.AreEqual(OdtPackage.MimeType, now.Entries[0].FullName, "what the package is, first");
        Assert.AreEqual(now.Entries[0].Length, now.Entries[0].CompressedLength, "and stored");

        foreach (var entry in was.Entries)
        {
            using var before = new MemoryStream();
            using var after = new MemoryStream();
            using (var read = entry.Open()) read.CopyTo(before);
            using (var read = now.GetEntry(entry.FullName)!.Open()) read.CopyTo(after);

            CollectionAssert.AreEqual(before.ToArray(), after.ToArray(), $"{entry.FullName} is the bytes it was");
        }
    }

    [TestMethod]
    public async Task AFlatDocument_HoldsTheSettings_AndGivesThemBackAfterItsContent()
    {
        var flat = await OdtFlat.FlattenAsync(VirtualFileSystem.Instance, OdtPackage.Read(Package())!, folder: null);
        StringAssert.Contains(flat, "Zanzibar", "the settings written into the flat document");

        var text = await OdtFlat.UnflattenAsync(VirtualFileSystem.Instance, flat, Path.Combine(_folder, "parted"), OdtPackage.TextType);
        StringAssert.Contains(OdtPackage.Parts(text).Settings ?? string.Empty, "Zanzibar", "and read back as the text's settings part");
    }

    /// <summary>A package of <paramref name="entries"/>, by their paths in it, written as UTF-8.</summary>
    private static byte[] Packed(params (string Name, string Said)[] entries)
    {
        using var packed = new MemoryStream();
        using (var zip = new ZipArchive(packed, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, said) in entries)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(said));
            }
        }

        return packed.ToArray();
    }

    [TestMethod]
    public void APackageProtectedByAPassword_IsRefused_RatherThanReadAsNoise()
    {
        var manifest = "<manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\" manifest:version=\"1.3\">"
                       + "<manifest:file-entry manifest:full-path=\"content.xml\" manifest:media-type=\"text/xml\"><manifest:encryption-data manifest:checksum-type=\"SHA1/1K\"/>"
                       + "</manifest:file-entry></manifest:manifest>";

        var refused = Assert.ThrowsExactly<InvalidDataException>(() => OdtPackage.Read(Packed((OdtPackage.MimeType, OdtPackage.TextType), (OdtPackage.Manifest, manifest), (OdtPackage.Content, "\u0001\u0002 noise"))));
        StringAssert.Contains(refused.Message, "password");
    }

    [TestMethod]
    public void APartWrittenCutShort_KeepsToItself_TheContentAfterItPartedOutWhole()
    {
        var cut = OdtTexts.Styles[..(OdtTexts.Styles.Length / 2)];
        var parts = OdtPackage.Parts(cut + OdtTexts.Content + Settings);

        Assert.AreEqual(cut, parts.Styles, "the styles part as broken as it was written");
        Assert.AreEqual(OdtTexts.Content, parts.Content, "and the content, whole, its own");
        Assert.AreEqual(Settings, parts.Settings);
    }

    [TestMethod]
    public async Task ADocumentDeclaringItsDocumentType_IsWrittenFlat()
    {
        var declared = OdtTexts.Content.Replace("?>", "?><!DOCTYPE office:document-content PUBLIC \"-//OpenOffice.org//DTD OfficeDocument 1.0//EN\" \"office.dtd\">", StringComparison.Ordinal);
        var flat = await OdtFlat.FlattenAsync(VirtualFileSystem.Instance, OdtTexts.Styles + declared, folder: null);

        StringAssert.Contains(flat, "office:document", "written flat, the document type passed over as an office suite passes it");
    }

    [TestMethod]
    public async Task AFormsImageControl_CarriesItsPicture_ThroughAFlatDocumentAndBack()
    {
        byte[] picture = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
        var content = OdtTexts.Content.Replace("<office:text>",
            "<office:text><office:forms><form:form xmlns:form=\"urn:oasis:names:tc:opendocument:xmlns:form:1.0\" form:name=\"F\"><form:image-frame form:name=\"I\" form:image-data=\"Pictures/face.png\"/></form:form></office:forms>",
            StringComparison.Ordinal);

        var folder = Path.Combine(_folder, "package");
        Directory.CreateDirectory(Path.Combine(folder, "Pictures"));
        await File.WriteAllBytesAsync(Path.Combine(folder, "Pictures", "face.png"), picture);

        var flat = await OdtFlat.FlattenAsync(VirtualFileSystem.Instance, OdtTexts.Styles + content, folder);
        StringAssert.Contains(flat, "data:image/png;base64,", "carried in the flat document, as no attribute holds binary data");

        var parted = Path.Combine(_folder, "parted");
        var text = await OdtFlat.UnflattenAsync(VirtualFileSystem.Instance, flat, parted, OdtPackage.TextType);
        var named = System.Text.RegularExpressions.Regex.Match(text, "form:image-data=\"([^\"]+)\"").Groups[1].Value;

        StringAssert.StartsWith(named, "Pictures/", "named as a picture of the package again");
        CollectionAssert.AreEqual(picture, await File.ReadAllBytesAsync(Path.Combine(parted, named.Replace('/', Path.DirectorySeparatorChar))));
    }
}
