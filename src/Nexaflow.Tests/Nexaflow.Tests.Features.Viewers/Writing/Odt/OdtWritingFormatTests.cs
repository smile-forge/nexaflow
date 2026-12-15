using System.IO;
using System.IO.Compression;
using System.Text;

using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.Odt;
using Nexaflow.Features.Writing.Odt.Search;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Writing.Odt;

/// <summary>
/// An OpenDocument on a Writing page: a package unpacked and handed to the surface as its styles part and its content part, one view and an
/// outline, a footer of the words and paragraphs it draws, the assistant reading and writing it a paragraph at a time, folder search finding
/// its words — and a save packing it again with what it says it is first and stored, every part not written in kept as it was.
/// </summary>
[TestClass]
[CoversNode("writing-odt")]
public class OdtWritingFormatTests
{
    private static readonly byte[] Picture = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private string _folder = "";

    [TestInitialize]
    public void Setup() => _folder = TestTemp.CreateSubdirectory("nexaflow-odt-").FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    /// <summary>A package as an office suite writes one: what it is, first and stored; its manifest, content, styles and a picture.</summary>
    private string Package(string name = "report.odt", string? content = null)
    {
        var path = Path.Combine(_folder, name);

        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        Entry(zip, OdtPackage.MimeType, Encoding.ASCII.GetBytes(OdtPackage.TextType), CompressionLevel.NoCompression);
        Entry(zip, "META-INF/manifest.xml", Encoding.UTF8.GetBytes("<manifest:manifest xmlns:manifest=\"urn:oasis:names:tc:opendocument:xmlns:manifest:1.0\"/>"), CompressionLevel.Optimal);
        Entry(zip, OdtPackage.Content, Encoding.UTF8.GetBytes(content ?? OdtTexts.Content), CompressionLevel.Optimal);
        Entry(zip, OdtPackage.Styles, Encoding.UTF8.GetBytes(OdtTexts.Styles), CompressionLevel.Optimal);
        Entry(zip, "Pictures/chart.png", Picture, CompressionLevel.Optimal);

        return path;
    }

    private static void Entry(ZipArchive zip, string name, byte[] bytes, CompressionLevel level)
    {
        using var stream = zip.CreateEntry(name, level).Open();
        stream.Write(bytes);
    }

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.ConfirmAsync(default!, default!, default).ReturnsForAnyArgs(true);
        shell.WatchFile(Arg.Any<string>(), Arg.Any<Action>()).Returns(Substitute.For<IFileWatch>());
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>()).Returns(Substitute.For<IUiTimer>());
        return shell;
    }

    [TestMethod]
    public void APackage_IsHandedToTheSurfaceAsItsStylesThenItsContent_OneView_WithAnOutline() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new OdtWritingFormat(), Package(), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            Assert.AreEqual(OdtParser.Language, vm.WrittenIn);
            Assert.AreEqual(OdtTexts.Styles + OdtTexts.Content, vm.Document.ToString(), "the parts themselves, not anything made of them");
            Assert.IsFalse(vm.HasViewChoice, "one view: its XML is not worth writing by hand");
            Assert.IsTrue(vm.OffersOutline, "its headings are the outline's");
            Assert.IsTrue(vm.IsReadOnly, "read-only until editing starts");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void ASave_PacksItAgain_WhatItIsFirstAndStored_EveryPartNotWrittenInKept() => AsyncPump.Run(async () =>
    {
        var path = Package();
        var vm = new WritingViewModel(new OdtWritingFormat(), path, Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            await vm.ToggleEditingCommand.ExecuteAsync(null);

            var at = vm.Document.ToString().IndexOf("importer", StringComparison.Ordinal);
            vm.Document.Write(ContentChange.Write(at, 0, "new "));
            await vm.SaveCommand.ExecuteAsync(null);
        }
        finally { vm.Release(); }

        using var zip = ZipFile.OpenRead(path);
        var first = zip.Entries[0];

        Assert.AreEqual(OdtPackage.MimeType, first.FullName, "what the package is, first");
        Assert.AreEqual(first.Length, first.CompressedLength, "and stored as it is");
        Assert.AreEqual(OdtPackage.TextType, Read(first));

        StringAssert.Contains(Read(zip.GetEntry(OdtPackage.Content)!), "<text:span text:style-name=\"T1\">new importer</text:span>");
        Assert.AreEqual(OdtTexts.Styles, Read(zip.GetEntry(OdtPackage.Styles)!), "the styles part as it was");
        CollectionAssert.AreEqual(Picture, Bytes(zip.GetEntry("Pictures/chart.png")!), "the picture as it was");
        Assert.IsNotNull(zip.GetEntry("META-INF/manifest.xml"));
    });

    [TestMethod]
    public void TheFooter_CountsTheWordsAndParagraphsItsTextDraws() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new OdtWritingFormat(), Package(), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            PageEngines.Show(vm.Editor, vm.WrittenIn);

            var (words, paragraphs) = (vm.Editor.Stats()!.Said[0].Count, vm.Editor.Stats()!.Said[1].Count);
            Assert.AreEqual(3, vm.StatusItems.Count, "words, paragraphs and the file's size");
            StringAssert.Contains(vm.StatusItems[0].Text, words.ToString("N0"));
            StringAssert.Contains(vm.StatusItems[1].Text, paragraphs.ToString("N0"));
            Assert.IsTrue(words > 20, $"the text's words, a table's cells and the footnote's among them: {words}");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void APackageHoldingNoText_IsRefused_AndSaysWhy() => AsyncPump.Run(async () =>
    {
        var shell = Shell();
        var vm = new WritingViewModel(new OdtWritingFormat(), Package(content: "<x/>"), shell, VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            Assert.AreEqual(string.Empty, vm.Document.ToString(), "nothing of it is drawn");
            shell.Received().ShowError(Arg.Is<string>(said => said.Contains("OpenDocument", StringComparison.Ordinal)));
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void AFlatDocument_IsReadWhole_AsTheXmlItIs() => AsyncPump.Run(async () =>
    {
        var path = Path.Combine(_folder, "flat.fodt");
        File.WriteAllText(path, OdtTexts.Content, new UTF8Encoding(false));

        var vm = new WritingViewModel(new OdtWritingFormat(), path, Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            Assert.AreEqual(OdtTexts.Content, vm.Document.ToString());
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void TheAssistant_ReadsItAParagraphAtATime_AndWritesOneAsAReaderWould()
    {
        var units = new OdtWritingFormat().UnitsOf(OdtTexts.Document);

        Assert.AreEqual("Quarterly report", units[0]);
        Assert.AreEqual("The importer was fixed in alpha42.", units[1]);
        Assert.AreEqual("Spaces: two  three\ttabbed\u2028broken & escaped \u00E9.", units[2]);

        var change = units.Written(1, 1, "Rewritten words");
        Assert.IsNotNull(change);

        var written = ContentDocument.Of(OdtTexts.Document).Apply(change).ToString();
        StringAssert.Contains(written, "<text:p text:style-name=\"P1\">");
        StringAssert.Contains(written, "Rewritten words");
        Assert.IsFalse(written.Contains("alpha42", StringComparison.Ordinal));
        Assert.AreEqual("Rewritten words", new OdtWritingFormat().UnitsOf(written)[1]);
    }

    [TestMethod]
    public void FolderSearch_ReadsAPackagesWords_NotItsXml() => AsyncPump.Run(async () =>
    {
        var extractor = new OdtTextExtractor(VirtualFileSystem.Instance);
        var path = Package();

        Assert.IsTrue(extractor.CanExtract(path));
        var words = await extractor.ExtractAsync(path, long.MaxValue, CancellationToken.None);

        StringAssert.Contains(words, "The importer was fixed in alpha42.");
        Assert.IsFalse(words!.Contains("style-name", StringComparison.Ordinal));
    });

    [TestMethod]
    public void TheFormat_IsOpenDocument_ForItsPackagesAndFlatFiles_CountedInParagraphs()
    {
        var format = new OdtWritingFormat();

        CollectionAssert.AreEqual(new[] { ".odt", ".ott", ".fodt" }, format.Extensions.ToArray());
        Assert.AreEqual(WritingUnit.Paragraphs, format.Unit);
        Assert.AreEqual(WritingViews.Rendered, format.Views);
        Assert.IsTrue(format.HasOutline);
        Assert.IsFalse(format.WritesAsTyped);
        Assert.IsTrue(format.Package!.Names("a.odt"));
        Assert.IsFalse(format.Package.Names("a.fodt"), "a flat document is read whole, not unpacked");
    }

    private static string Read(ZipArchiveEntry entry) => Encoding.UTF8.GetString(Bytes(entry));

    private static byte[] Bytes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var read = new MemoryStream();
        stream.CopyTo(read);

        return read.ToArray();
    }
}
