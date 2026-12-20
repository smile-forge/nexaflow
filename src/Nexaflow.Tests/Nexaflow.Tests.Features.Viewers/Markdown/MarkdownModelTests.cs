using System.IO;
using System.IO.Compression;
using System.Linq;

using Nexaflow.Features.Writing.Markdown;
using Nexaflow.Features.Writing.Model;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Editing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Markdown;

/// <summary>
/// What the Markdown tab knows without a page to show it: the file a document is read from and written to — a Markdown file or a package —
/// the words and lines it holds as it is written, a link into a document at a place, and its headings as the assistant reads them.
/// </summary>
[TestClass]
public class MarkdownModelTests
{
    private string _folder = "";

    [TestInitialize]
    public void Setup() => _folder = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "nexaflow-markdown-model-" + Guid.NewGuid().ToString("N"))).FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    // ── The counts ────────────────────────────────────────────────────────

    // ── The file ──────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("markdown-package")]
    public async Task AFileThatIsNotThere_IsANewDocument_ReadAsNothing()
    {
        using var file = new WritingSession(VirtualFileSystem.Instance, new MarkdownWritingFormat(), Path.Combine(_folder, "new.md"));

        Assert.IsNull(await file.ReadAsync());
        Assert.AreEqual(_folder, file.Folder, "what it will show is read beside where it will be saved");
    }

    [TestMethod]
    [CoversNode("markdown-package")]
    public async Task APackage_IsReadUnpackedInAFolderOfItsOwn_WhichIsLetGoOfWithTheDocument()
    {
        var package = Path.Combine(_folder, "pets.mdz");
        using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            using (var entry = new StreamWriter(zip.CreateEntry("document.md").Open())) entry.Write("# Pets\r\n\r\n![cat](attachments/cat.png)\r\n");
            using (var entry = zip.CreateEntry("attachments/cat.png").Open()) entry.Write([1, 2, 3]);
        }

        var file = new WritingSession(VirtualFileSystem.Instance, new MarkdownWritingFormat(), package);
        var text = await file.ReadAsync();

        Assert.IsNotNull(text);
        Assert.IsFalse(text.ToString().Contains('\r'), "line ends are made \\n");
        Assert.AreNotEqual(_folder, file.Folder, "its attachments are read where it was unpacked");
        Assert.IsTrue(File.Exists(Path.Combine(file.Folder!, "attachments", "cat.png")));

        var unpacked = file.Folder!;
        file.Dispose();
        Assert.IsFalse(Directory.Exists(unpacked), "the working folder goes with the document");
    }

    [TestMethod]
    [CoversNode("markdown-save-as")]
    public async Task SavedAsAMarkdownFileElsewhere_ItsPicturesGoBesideIt_AndOneMissingIsNamed()
    {
        var source = Directory.CreateDirectory(Path.Combine(_folder, "from")).FullName;
        var target = Directory.CreateDirectory(Path.Combine(_folder, "to")).FullName;
        Directory.CreateDirectory(Path.Combine(source, "pics"));
        File.WriteAllBytes(Path.Combine(source, "pics", "cat.png"), [1, 2, 3]);
        const string Markdown = "![cat](pics/cat.png)\n\n![dog](pics/dog.png)\n";

        using var file = new WritingSession(VirtualFileSystem.Instance, new MarkdownWritingFormat(), Path.Combine(source, "pets.md"));
        var lost = (await file.WriteAsAsync(ContentDocument.Of(Markdown), Path.Combine(target, "pets.md"))).Missing;

        Assert.AreEqual(1, lost.Count, "only the one not there is missing");
        Assert.AreEqual(Path.Combine("pics", "dog.png"), lost[0].Replace('/', Path.DirectorySeparatorChar), "the one not there is named, not lost without a word");
        Assert.IsTrue(File.Exists(Path.Combine(target, "pics", "cat.png")), "the picture it shows went beside the new file");
        Assert.AreEqual(Markdown, File.ReadAllText(Path.Combine(target, "pets.md")));
        Assert.AreEqual(Path.Combine(target, "pets.md"), file.Path, "the document is that file from now on");
        Assert.AreEqual(target, file.Folder, "and shows the pictures beside it");
    }

    [TestMethod]
    [CoversNode("markdown-package")]
    public async Task AFileEndedWithReturns_IsReadAsLineFeeds_AndWrittenBackAsItWas()
    {
        var path = Path.Combine(_folder, "notes.md");
        File.WriteAllBytes(path, [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes("# Notes\r\n\r\nOne line.\r\n")]);

        using var file = new WritingSession(VirtualFileSystem.Instance, new MarkdownWritingFormat(), path);
        var text = await file.ReadAsync();
        Assert.AreEqual("# Notes\n\nOne line.\n", text?.ToString(), "Markdown reads a line's end as a line feed");

        await file.WriteAsync(ContentDocument.Of(text + "Two lines.\n"));
        var written = File.ReadAllBytes(path);
        CollectionAssert.AreEqual(new byte[] { 0xEF, 0xBB, 0xBF }, written[..3], "the mark it opened with is kept");
        Assert.AreEqual("# Notes\r\n\r\nOne line.\r\nTwo lines.\r\n", System.Text.Encoding.UTF8.GetString(written[3..]), "its lines end as the file ended them");
    }

    [TestMethod]
    [CoversNode("markdown-package")]
    public async Task WhileEdited_AnotherProgramMayWriteTheFile_AndASaveOverWhatItWrote_IsWrittenOnlyWhenMeant()
    {
        var path = Path.Combine(_folder, "edited.md");
        File.WriteAllText(path, "# Edited\n");

        using var file = new WritingSession(VirtualFileSystem.Instance, new MarkdownWritingFormat(), path);
        await file.ReadAsync();

        File.WriteAllText(path, "another program");
        Assert.IsTrue(file.ChangedSinceRead, "nothing held it, so another program wrote it");

        await Assert.ThrowsExactlyAsync<WritingChangedOnDiskException>(() => file.WriteAsync(ContentDocument.Of("# Edited\n\nSaved.\n")));
        Assert.AreEqual("another program", File.ReadAllText(path), "what it wrote is not written over unasked");

        await file.WriteAsync(ContentDocument.Of("# Edited\n\nSaved.\n"), overChanges: true);
        Assert.AreEqual("# Edited\n\nSaved.\n", File.ReadAllText(path), "asked to, the save is put in its place");
        Assert.IsFalse(file.ChangedSinceRead, "what it wrote is no change to hear of");

        File.WriteAllText(path, "another program again");
        Assert.IsTrue(file.ChangedSinceRead, "and the save holds nothing after it");
    }

    [TestMethod]
    [CoversNode("markdown-package")]
    public async Task AFileAnotherProgramIsWriting_IsNotSaved_SayingSo()
    {
        var path = Path.Combine(_folder, "busy.md");
        File.WriteAllText(path, "# Busy\n");

        using var file = new WritingSession(VirtualFileSystem.Instance, new MarkdownWritingFormat(), path);
        await file.ReadAsync();

        using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
            await Assert.ThrowsExactlyAsync<WritingInUseException>(() => file.WriteAsync(ContentDocument.Of("# Saved\n"), overChanges: true));

        Assert.AreEqual("# Busy\n", File.ReadAllText(path), "nothing is written over another program's writing");

        await file.WriteAsync(ContentDocument.Of("# Saved\n"));
        Assert.AreEqual("# Saved\n", File.ReadAllText(path), "once it lets go, the save goes in");
    }

    // ── A link into a document at a place ─────────────────────────────────

    [TestMethod]
    [CoversNode("markdown-place-links")]
    public void ALinkIntoAMarkdownFileAtAPlace_IsReadAsTheFileAndThePlace()
    {
        var path = Path.Combine(_folder, "pets notes.md");
        var link = PlaceLink.Read(new Uri(path).AbsoluteUri + "#heading:big%20cats");

        Assert.IsNotNull(link);
        Assert.AreEqual(path, link.Path);
        Assert.AreEqual("heading:big cats", link.Place, "the place is read unescaped");

        Assert.IsNull(PlaceLink.Read(new Uri(path).AbsoluteUri), "a link to the file alone is the shell's to route");
        Assert.IsNull(PlaceLink.Read(new Uri(Path.Combine(_folder, "pets.txt")).AbsoluteUri + "#heading:x"), "only a Markdown document has places");
        Assert.IsNull(PlaceLink.Read("https://example.com/pets.md#heading:x"), "nor is a web page one");
    }

    // ── The headings, as the assistant reads them ─────────────────────────

    [TestMethod]
    [CoversNode("writing-ai-context")]
    public void TheHeadings_AreIndentedByWhatHoldsThem_AndCutShortPastTheMost()
    {
        Assert.AreEqual("Pets\n  Cats\n    Kittens\n  Dogs", DocumentHeadings.Indented("# Pets\n\n## Cats\n\n### Kittens\n\n## Dogs\n"));
        Assert.AreEqual(string.Empty, DocumentHeadings.Indented("Only words.\n"));

        var many = string.Concat(Enumerable.Range(1, 5).Select(n => $"# H{n}\n\n"));
        Assert.AreEqual("H1\nH2\nH3\n  …", DocumentHeadings.Indented(many, most: 3));
    }
}
