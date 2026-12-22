using System.IO;
using System.IO.Compression;
using System.Text;

using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.Docx;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Writing.Docx;

/// <summary>
/// A Word document on a Writing page: handed to the surface as its package's parts, one view and an outline of its headings; a footer of
/// the words and paragraphs it draws; a package holding no Word document refused rather than drawn; and only read, though what is saved of
/// one written in is the document as written, every part nobody typed in kept byte for byte.
/// </summary>
[TestClass]
[CoversNode("writing-docx")]
public class DocxWritingFormatTests
{
    private const string Body = "<w:p><w:r><w:t>Dear Ada,</w:t></w:r></w:p><w:p><w:r><w:t>The café opens at nine.</w:t></w:r></w:p>";

    /// <summary>A part nobody types in, kept as written: what every save must leave as it found it.</summary>
    private const string Kept = "<?xml version=\"1.0\"?><Kept xmlns=\"urn:nexaflow:kept\">  spaced   just so  </Kept>";

    private string _folder = "";

    [TestInitialize]
    public void Setup() => _folder = TestTemp.CreateSubdirectory("nexaflow-docx-").FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    /// <summary>A Word document holding <paramref name="body"/>, and a part of its own nothing reads, written as Word writes a package.</summary>
    private string Written(string body = Body, string name = "letter.docx", bool word = true)
    {
        var path = Path.Combine(_folder, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        void Part(string at, string text)
        {
            using var stream = zip.CreateEntry(at).Open();
            var bytes = Encoding.UTF8.GetBytes(text);
            stream.Write(bytes, 0, bytes.Length);
        }

        Part("[Content_Types].xml",
             "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
             + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
             + (word ? "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" : "")
             + "</Types>");
        Part("_rels/.rels",
             "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
             + (word ? "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" : "")
             + "</Relationships>");
        Part("custom/kept.xml", Kept);
        if (word)
            Part("word/document.xml",
                 "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>"
                 + body + "</w:body></w:document>");

        return path;
    }

    private static string PartOf(string package, string at)
    {
        using var zip = ZipFile.OpenRead(package);
        using var reader = new StreamReader(zip.GetEntry(at)!.Open(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    private static IShellServices Shell(Action<Action>? settled = null)
    {
        var shell = Substitute.For<IShellServices>();
        shell.ConfirmAsync(default!, default!, default).ReturnsForAnyArgs(true);
        shell.WatchFile(Arg.Any<string>(), Arg.Any<Action>()).Returns(Substitute.For<IFileWatch>());
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Do<Action>(elapsed => settled?.Invoke(elapsed)), Arg.Any<UiTimerPriority>())
             .Returns(Substitute.For<IUiTimer>());
        return shell;
    }

    [TestMethod]
    public void ADocument_IsHandedToTheSurfaceAsItsPackagesParts_OneView_WithAnOutline() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new DocxWritingFormat(), Written(), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            Assert.AreEqual(DocxParser.Language, vm.WrittenIn);
            StringAssert.StartsWith(vm.Document.ToString(), DocxPackageText.Opening, "the package's parts, laid out as one text");
            StringAssert.Contains(vm.Document.ToString(), "The café opens at nine.");
            Assert.IsFalse(vm.HasViewChoice, "one view: its markup is not worth writing by hand");
            Assert.IsTrue(vm.OffersOutline, "an outline of its headings");
            Assert.IsTrue(vm.IsReadOnly);
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void ADocument_IsOnlyRead_WithNoEditingToStart_AndNothingForTheAssistantToWriteWith() => AsyncPump.Run(async () =>
    {
        foreach (var (path, draft) in new[] { (Written(), null), (Written(name: "draft.docx"), _folder), (Path.Combine(_folder, "new.docx"), (string?)null) })
        {
            var vm = new WritingViewModel(new DocxWritingFormat(), path, Shell(), VirtualFileSystem.Instance, draftFolder: draft);
            try
            {
                await vm.Loaded;

                Assert.IsFalse(vm.OffersEditing, "the page shows no Edit");
                Assert.IsFalse(vm.ToggleEditingCommand.CanExecute(null));
                await vm.EnsureEditingAsync();
                Assert.IsTrue(vm.IsReadOnly, $"{Path.GetFileName(path)}: nothing starts it");
                Assert.IsTrue(vm.SaveAsCommand.CanExecute(null), "it can still be saved as another file");
                StringAssert.Contains(vm.GetContext(), "cannot be edited here");

                CollectionAssert.AreEquivalent(
                    new[] { "read_document", "read_paragraphs", "find_text", "copy_visible_text", "select_text", "reload_from_disk", "save_as", "show_outline" },
                    vm.GetClientTools().Select(tool => tool.Name).ToArray(), "only what reads it");
            }
            finally { vm.Release(); }
        }
    });

    [TestMethod]
    public void APackageWhosePartNamesArePercentEncoded_IsOpened_ItsMainPartFoundByItsRelationship() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new DocxWritingFormat(), TestSampleData.Path("office", "relocated.docx"), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            Assert.AreEqual(DocxParser.Language, vm.WrittenIn, "a Word document, though nothing of it is at word/");
            StringAssert.Contains(vm.Document.ToString(), OfficeSamples.RelocatedBodyNeedle);
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void TheFooter_CountsTheWordsAndParagraphsItDraws_AndTheFilesSize() => AsyncPump.Run(async () =>
    {
        var vm = new WritingViewModel(new DocxWritingFormat(), Written(), Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            PageEngines.Show(vm.Editor, vm.WrittenIn);

            Assert.AreEqual(3, vm.StatusItems.Count, "words, paragraphs and the file's size");
            StringAssert.Contains(vm.StatusItems[0].Text, "7", "Dear Ada, / The café opens at nine.");
            StringAssert.Contains(vm.StatusItems[1].Text, "2");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void TheFooter_IsCountedAgainOnceChangesSettle_NotAtEveryKey() => AsyncPump.Run(async () =>
    {
        Action? settle = null;
        var vm = new WritingViewModel(new DocxWritingFormat { CanBeEdited = true }, Written(), Shell(settled: elapsed => settle = elapsed), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            PageEngines.Show(vm.Editor, vm.WrittenIn);
            await vm.ToggleEditingCommand.ExecuteAsync(null);

            var at = vm.Document.ToString().IndexOf("Dear", StringComparison.Ordinal);
            vm.Document.Write(ContentChange.Write(at, 0, "My "));
            StringAssert.Contains(vm.StatusItems[0].Text, "7", "a change says the counts are stale; they are not read again yet");

            Assert.IsNotNull(settle, "the page counts once changes settle");
            settle!();
            StringAssert.Contains(vm.StatusItems[0].Text, "8");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void APackageHoldingNoWordDocument_IsRefused_AndSaysWhy_RatherThanDrawn() => AsyncPump.Run(async () =>
    {
        var shell = Shell();
        var vm = new WritingViewModel(new DocxWritingFormat(), Written(word: false), shell, VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;

            Assert.AreEqual(string.Empty, vm.Document.ToString(), "nothing of it is drawn");
            shell.Received().ShowError(Arg.Is<string>(said => said.Contains("Word", StringComparison.Ordinal)));
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void WhatIsSaved_IsTheDocumentWrittenIn_EveryPartNobodyTypedInKeptAsItWas() => AsyncPump.Run(async () =>
    {
        var path = Written();
        var vm = new WritingViewModel(new DocxWritingFormat { CanBeEdited = true }, path, Shell(), VirtualFileSystem.Instance);
        try
        {
            await vm.Loaded;
            await vm.ToggleEditingCommand.ExecuteAsync(null);

            var at = vm.Document.ToString().IndexOf("nine", StringComparison.Ordinal) + "nine".Length;
            vm.Document.Write(ContentChange.Write(at, 0, " sharp"));
            await vm.SaveCommand.ExecuteAsync(null);

            StringAssert.Contains(PartOf(path, "word/document.xml"), "The café opens at nine sharp.", "what was typed, written where it was typed");
            Assert.AreEqual(Kept, PartOf(path, "custom/kept.xml"), "a part nobody typed in, saved as it was");
        }
        finally { vm.Release(); }
    });

    [TestMethod]
    public void TheFormat_IsWord_ForItsDocumentsAndTemplates_CountedInParagraphs_SavedAsWhatItWasOpenedAs()
    {
        var format = new DocxWritingFormat();

        CollectionAssert.AreEquivalent((string[])[".docx", ".dotx"], format.Extensions.ToArray(), "documents and templates — none carrying macros");
        Assert.AreEqual(WritingUnit.Paragraphs, format.Unit);
        Assert.AreEqual(WritingViews.Rendered, format.Views);
        Assert.IsFalse(format.WritesAsTyped, "what is typed is words among markup, never the source as a whole");
        Assert.IsNotNull(format.Package, "a package, unpacked while open and packed again on save");

        Assert.AreEqual(".dotx", format.SaveTypesFor(@"C:\letters\letterhead.dotx")[0].Extension, "a template stays one");
        Assert.AreEqual(".docx", format.SaveTypesFor(@"C:\letters\plain.docx").Single().Extension);
    }
}
