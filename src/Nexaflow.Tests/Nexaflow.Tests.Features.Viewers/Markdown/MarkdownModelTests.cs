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

    [TestMethod]
    [CoversNode("markdown-doc-stats")]
    public void TheCounts_CarriedThroughEachEdit_AreWhatCountingAfreshGives()
    {
        var document = new EditedDocument();
        var counts = new DocumentCounts();
        document.Changed += (_, change) => counts.Carry(change);

        document.Load("# Title\n\nBody text here.\n");
        Assert.AreEqual(5, counts.Words);
        Assert.AreEqual(3, counts.Lines, "the trailing newline ends the third line rather than starting a fourth");

        // A word split in two, a line broken, a word joined back, a whole line taken away: each counted by what it touched.
        foreach (var (start, length, text) in new[] { (11, 0, " "), (16, 0, "\n"), (11, 1, ""), (0, 8, "") })
        {
            document.Write(ContentChange.Write(start, length, text));

            var fresh = new DocumentCounts();
            fresh.Count(document.ToString());
            Assert.AreEqual(fresh.Words, counts.Words, $"words after writing '{text}' at {start}");
            Assert.AreEqual(fresh.Lines, counts.Lines, $"lines after writing '{text}' at {start}");
        }
    }

    [TestMethod]
    [CoversNode("markdown-doc-stats")]
    public void NothingWritten_IsNoLines_NotOneBlankOne()
    {
        var counts = new DocumentCounts();
        counts.Count(string.Empty);

        Assert.AreEqual(0, counts.Words);
        Assert.AreEqual(0, counts.Lines);
    }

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
        Assert.IsFalse(text.Contains('\r'), "line ends are made \\n");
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
        var lost = (await file.WriteAsAsync(Markdown, Path.Combine(target, "pets.md"))).Missing;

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
        Assert.AreEqual("# Notes\n\nOne line.\n", text, "Markdown reads a line's end as a line feed");

        await file.WriteAsync(text + "Two lines.\n");
        var written = File.ReadAllBytes(path);
        CollectionAssert.AreEqual(new byte[] { 0xEF, 0xBB, 0xBF }, written[..3], "the mark it opened with is kept");
        Assert.AreEqual("# Notes\r\n\r\nOne line.\r\nTwo lines.\r\n", System.Text.Encoding.UTF8.GetString(written[3..]), "its lines end as the file ended them");
    }

    [TestMethod]
    [CoversNode("markdown-package")]
    public async Task Held_NoOtherProgramWritesTheFile_UntilItIsLetGo_AndASaveStillDoes()
    {
        var path = Path.Combine(_folder, "held.md");
        File.WriteAllText(path, "# Held\n");

        using var file = new WritingSession(VirtualFileSystem.Instance, new MarkdownWritingFormat(), path);
        await file.ReadAsync();

        Assert.AreEqual(ContentFileHold.Held, file.Hold());
        Assert.ThrowsExactly<IOException>(() => File.WriteAllText(path, "another program"), "held, nothing else writes it");

        await file.WriteAsync("# Held\n\nSaved.\n");
        Assert.AreEqual("# Held\n\nSaved.\n", File.ReadAllText(path), "the page's own save is put in its place");
        Assert.IsTrue(file.IsHeld, "and holds it again");
        Assert.IsFalse(file.MayHaveChanged, "what it wrote is no change to hear of");

        file.LetGo();
        File.WriteAllText(path, "another program");
        Assert.IsTrue(file.MayHaveChanged);
    }

    [TestMethod]
    [CoversNode("markdown-package")]
    public async Task AFileChangedSinceItWasRead_IsNotHeld_UntilItIsReadAgain()
    {
        var path = Path.Combine(_folder, "changed.md");
        File.WriteAllText(path, "# First\n");

        using var file = new WritingSession(VirtualFileSystem.Instance, new MarkdownWritingFormat(), path);
        await file.ReadAsync();
        File.WriteAllText(path, "# Changed elsewhere, and longer\n");

        Assert.AreEqual(ContentFileHold.Changed, file.Hold(), "what would be saved over is not what was read");
        Assert.IsFalse(file.IsHeld);

        await file.ReadAsync();
        Assert.AreEqual(ContentFileHold.Held, file.Hold());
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
