using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.Odt;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Writing.Odt;

/// <summary>
/// Save as between OpenDocument's two ways of writing a text: a package saved flat holds its pictures and both parts' styles in the one file,
/// two styles of one name kept apart; a flat document saved as a package has its pictures written out and a manifest naming every file; a text
/// saved as a template says it is one — and the page is the file it was saved as from then on, written as that file reads.
/// </summary>
[TestClass]
[CoversNode("writing-odt")]
public class OdtSaveAsTests
{
    private static readonly byte[] Picture = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private const string Office = "urn:oasis:names:tc:opendocument:xmlns:office:1.0";

    private string _folder = "";

    [TestInitialize]
    public void Setup() => _folder = TestTemp.CreateSubdirectory("nexaflow-odt-save-as-").FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    /// <summary>The sample's content with a picture shown from the package, and an automatic paragraph style named as the styles part's header's is.</summary>
    private static string Content() =>
        OdtTexts.Content
            .Replace("xmlns:xlink=", "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" xmlns:svg=\"urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0\" xmlns:xlink=", StringComparison.Ordinal)
            .Replace("<office:text>", "<office:text><text:p text:style-name=\"P1\"><draw:frame text:anchor-type=\"as-char\" svg:width=\"2cm\" svg:height=\"1cm\"><draw:image xlink:href=\"Pictures/chart.png\"/></draw:frame></text:p>", StringComparison.Ordinal);

    /// <summary>The sample's styles with its header written in an automatic style of its own, named P1 as the content's centred paragraphs are.</summary>
    private static string Styles() =>
        OdtTexts.Styles
            .Replace("<office:automatic-styles>", "<office:automatic-styles><style:style style:name=\"P1\" style:family=\"paragraph\" style:parent-style-name=\"Standard\"><style:paragraph-properties fo:text-align=\"end\"/></style:style>", StringComparison.Ordinal)
            .Replace("<style:header><text:p text:style-name=\"Standard\">", "<style:header><text:p text:style-name=\"P1\">", StringComparison.Ordinal);

    private string Package(string name = "report.odt")
    {
        var path = Path.Combine(_folder, name);

        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Entry(zip, OdtPackage.MimeType, Encoding.ASCII.GetBytes(OdtPackage.TextType), CompressionLevel.NoCompression);
        Entry(zip, OdtPackage.Manifest, Encoding.UTF8.GetBytes(
            "<manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\" manifest:version=\"1.3\">"
            + "<manifest:file-entry manifest:full-path=\"/\" manifest:version=\"1.3\" manifest:media-type=\"application/vnd.oasis.opendocument.text\"/>"
            + "<manifest:file-entry manifest:full-path=\"Pictures/chart.png\" manifest:media-type=\"image/png\"/></manifest:manifest>"), CompressionLevel.Optimal);
        Entry(zip, OdtPackage.Content, Encoding.UTF8.GetBytes(Content()), CompressionLevel.Optimal);
        Entry(zip, OdtPackage.Styles, Encoding.UTF8.GetBytes(Styles()), CompressionLevel.Optimal);
        Entry(zip, "Pictures/chart.png", Picture, CompressionLevel.Optimal);

        return path;
    }

    private static void Entry(ZipArchive zip, string name, byte[] bytes, CompressionLevel level)
    {
        using var stream = zip.CreateEntry(name, level).Open();
        stream.Write(bytes);
    }

    private static IShellServices Picking(string? target)
    {
        var shell = Substitute.For<IShellServices>();
        shell.ConfirmAsync(default!, default!, default).ReturnsForAnyArgs(true);
        shell.WatchFile(Arg.Any<string>(), Arg.Any<Action>()).Returns(Substitute.For<IFileWatch>());
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>()).Returns(Substitute.For<IUiTimer>());
        shell.PickSaveFileAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<SaveFileType>>(), Arg.Any<string?>(), Arg.Any<long>()).Returns(Task.FromResult(target));
        return shell;
    }

    /// <summary>The document at <paramref name="path"/> saved as <paramref name="target"/> on a Writing page, and the page as it then stands.</summary>
    private static async Task<WritingViewModel> SavedAs(string path, string target)
    {
        var vm = new WritingViewModel(new OdtWritingFormat(), path, Picking(target), VirtualFileSystem.Instance);
        await vm.Loaded;
        await vm.SaveAsCommand.ExecuteAsync(null);
        return vm;
    }

    [TestMethod]
    public void SaveAs_OffersTheKindItWasOpenedAsFirst_ThenTheOthers()
    {
        var format = new OdtWritingFormat();

        CollectionAssert.AreEqual(new[] { ".odt", ".ott", ".fodt" }, format.SaveTypesFor("a.odt").Select(type => type.Extension).ToArray());
        CollectionAssert.AreEqual(new[] { ".fodt", ".odt", ".ott" }, format.SaveTypesFor("a.fodt").Select(type => type.Extension).ToArray());
        CollectionAssert.AreEqual(new[] { ".ott", ".odt", ".fodt" }, format.SaveTypesFor("a.ott").Select(type => type.Extension).ToArray());
    }

    [TestMethod]
    public void APackageSavedFlat_HoldsItsPictureAndBothPartsStyles_AndIsThatFileFromThen() => AsyncPump.Run(async () =>
    {
        var target = Path.Combine(_folder, "flat.fodt");
        var vm = await SavedAs(Package(), target);
        try
        {
            var written = File.ReadAllText(target);
            var document = XDocument.Parse(written).Root!;
            XNamespace office = Office;

            Assert.AreEqual(office + "document", document.Name, "one document");
            CollectionAssert.AreEqual(new[] { "font-face-decls", "styles", "automatic-styles", "master-styles", "body" },
                                      document.Elements().Select(element => element.Name.LocalName).ToArray(), "in the order a flat document keeps its parts");

            var binary = document.Descendants(office + "binary-data").Single();
            CollectionAssert.AreEqual(Picture, Convert.FromBase64String(binary.Value), "the picture written into it");
            Assert.IsFalse(written.Contains("Pictures/chart.png", StringComparison.Ordinal), "and no longer linked to the package");

            StringAssert.Contains(written, "style:name=\"P1_1\"", "the header's style kept apart from the body's of the same name");
            StringAssert.Contains(written, "<style:header><text:p text:style-name=\"P1_1\">", "and the header written in its own");

            Assert.AreEqual(target, vm.FilePath, "the page is the flat file from then on");
            Assert.AreEqual(written.ReplaceLineEndings("\n"), vm.Document.ToString().ReplaceLineEndings("\n"), "written as that file reads");
            Assert.IsFalse(vm.IsDirty);
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void AFlatDocumentSavedAsAPackage_WritesItsPictureOut_AndItsManifestNamesEveryFile() => AsyncPump.Run(async () =>
    {
        var flat = Path.Combine(_folder, "flat.fodt");
        var unpacked = Path.Combine(_folder, "unpacked");
        var opened = await OdtPackage.UnpackAsync(VirtualFileSystem.Instance, Package(), unpacked);
        File.WriteAllText(flat, await OdtFlat.FlattenAsync(VirtualFileSystem.Instance, opened.Document.ToString(), opened.Folder), new UTF8Encoding(false));

        var target = Path.Combine(_folder, "again.odt");
        var vm = await SavedAs(flat, target);
        try
        {
            using var zip = ZipFile.OpenRead(target);

            Assert.AreEqual(OdtPackage.MimeType, zip.Entries[0].FullName, "what the package is, first");
            Assert.AreEqual(OdtPackage.TextType, Encoding.ASCII.GetString(Bytes(zip.Entries[0])));

            var picture = zip.Entries.Single(entry => entry.FullName.StartsWith("Pictures/", StringComparison.Ordinal) && entry.FullName.EndsWith(".png", StringComparison.Ordinal));
            CollectionAssert.AreEqual(Picture, Bytes(picture), "the picture written out of it");

            var manifest = Encoding.UTF8.GetString(Bytes(zip.GetEntry(OdtPackage.Manifest)!));
            StringAssert.Contains(manifest, $"manifest:full-path=\"{picture.FullName}\"", "the manifest names it");
            StringAssert.Contains(manifest, "manifest:full-path=\"/\"");

            var content = Encoding.UTF8.GetString(Bytes(zip.GetEntry(OdtPackage.Content)!));
            var styles = Encoding.UTF8.GetString(Bytes(zip.GetEntry(OdtPackage.Styles)!));
            StringAssert.Contains(content, $"xlink:href=\"{picture.FullName}\"", "what showed it links to it");
            StringAssert.Contains(content, "<office:body>");
            StringAssert.Contains(styles, "<office:master-styles>");
            StringAssert.Contains(styles, "<style:page-layout style:name=\"pm1\">", "the page layout the master page names, in the styles part");

            Assert.AreEqual(target, vm.FilePath);
            Assert.AreEqual(styles + content, vm.Document.ToString(), "the page holds the parts as the package reads them");
            Assert.IsFalse(vm.IsDirty);
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void ATextSavedAsATemplate_SaysItIsATemplate() => AsyncPump.Run(async () =>
    {
        var target = Path.Combine(_folder, "letter.ott");
        var vm = await SavedAs(Package(), target);
        vm.Release();

        using var zip = ZipFile.OpenRead(target);
        Assert.AreEqual(OdtPackage.TemplateType, Encoding.ASCII.GetString(Bytes(zip.Entries[0])));
        StringAssert.Contains(Encoding.UTF8.GetString(Bytes(zip.GetEntry(OdtPackage.Manifest)!)), $"manifest:media-type=\"{OdtPackage.TemplateType}\"",
                              "its manifest says so too");
    });

    private static byte[] Bytes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
