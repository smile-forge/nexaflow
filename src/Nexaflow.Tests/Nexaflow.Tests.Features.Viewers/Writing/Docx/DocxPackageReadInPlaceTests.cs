using System.IO;
using System.IO.Compression;
using System.Text;

using Nexaflow.Features.Compressed.Handlers;
using Nexaflow.Features.Writing.Docx;
using Nexaflow.IO.Common;
using Nexaflow.IO.Documents.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Writing.Docx;

/// <summary>
/// A Word document read where it stands: nothing of it laid out anywhere, its parts read from inside the package through the file system and
/// the files it names read from there too; saved as opened, every entry the bytes it was — a part with a mark, one in UTF-16 — and a part
/// typed in written as the text says while every other keeps its bytes, even saved over the package it was read from and saved again after
/// the edit was taken back.
/// </summary>
[TestClass]
[CoversNode("writing-docx")]
public class DocxPackageReadInPlaceTests
{
    private const string Types =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
        + "<Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/>"
        + "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>"
        + "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/></Types>";

    private const string Styles =
        "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n<w:styles xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"/>";

    private static readonly byte[] Picture = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

    private string _folder = "";

    [TestInitialize]
    public void Setup() => _folder = TestTemp.CreateSubdirectory("nexaflow-docx-in-place-").FullName;

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    /// <summary>
    /// The main document, long enough to be held as a rope over its part's bytes: a paragraph a line, its lines ended with a return and a
    /// line feed, written after the mark UTF-8 opens with.
    /// </summary>
    private static string Body()
    {
        var body = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\r\n<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>\r\n");
        for (var paragraph = 0; paragraph < 2000; paragraph++) body.Append("<w:p><w:r><w:t>Word ").Append(paragraph).Append("</w:t></w:r></w:p>\r\n");

        return body.Append("</w:body></w:document>").ToString();
    }

    /// <summary>Every entry of the package, by its name, as its bytes.</summary>
    private static Dictionary<string, byte[]> Entries(string package)
    {
        using var zip = ZipFile.OpenRead(package);
        return zip.Entries.Where(static entry => !entry.FullName.EndsWith('/')).ToDictionary(static entry => entry.FullName, static entry =>
        {
            using var read = entry.Open();
            using var bytes = new MemoryStream();
            read.CopyTo(bytes);
            return bytes.ToArray();
        });
    }

    /// <summary>A package of <see cref="Types"/>, <see cref="Body"/> with its mark, <see cref="Styles"/> in UTF-16 with its, and a picture.</summary>
    private string Package(string named)
    {
        var path = Path.Combine(_folder, named);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);

        foreach (var (name, bytes) in new[]
                 {
                     ("[Content_Types].xml", Encoding.UTF8.GetBytes(Types)),
                     ("word/document.xml", [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(Body())]),
                     ("word/styles.xml", [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(Styles)]),
                     ("word/media/image1.png", Picture),
                 })
        {
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(bytes);
        }

        return path;
    }

    [TestMethod]
    public async Task Opened_NothingIsLaidOut_ItsPartsAndFilesAreReadFromInsideIt()
    {
        var package = Package("report.docx");
        var draft = Path.Combine(_folder, "draft");

        var opened = await DocxPackage.UnpackAsync(VirtualFileSystem.Instance, package, draft);

        Assert.AreEqual(package, opened.Folder, "the files it names are read from inside the package");
        Assert.IsFalse(Directory.Exists(draft) && Directory.EnumerateFileSystemEntries(draft).Any(), "nothing of it is laid out");
        CollectionAssert.AreEqual(Picture, await VirtualFileSystem.Instance.ReadAllBytesAsync(Path.Combine(opened.Folder, "word", "media", "image1.png")));

        var text = opened.Document.ToString();
        StringAssert.StartsWith(text, "<?docx-part /[Content_Types].xml?>\n");
        StringAssert.Contains(text, "<?docx-part /word/styles.xml utf-16 bom?>\n" + Styles, "a part in UTF-16 is read as its characters, its line naming how its bytes are written");
        StringAssert.Contains(text, "<?docx-part /word/document.xml bom?>\n" + Body(), "the main document last, as written");
    }

    /// <summary>What a package's parts are said to be does not make it a Word document: a part written in Word's markup does.</summary>
    [TestMethod]
    [DataRow("text.docx", true)]
    [DataRow("strict.docx", true)]
    [DataRow("relocated.docx", true)]
    [DataRow("empty.docx", true)]
    [DataRow("template.dotx", true)]
    [DataRow("not-word.docx", false)]
    public async Task APackageHoldingNoWordMarkup_IsRefused(string sample, bool opens)
    {
        var vfs = new VirtualFileSystem();
        vfs.RegisterHandler(new ZipArchiveHandler());
        var read = await DocxPackage.UnpackAsync(vfs, TestSampleData.Path("office", sample), Path.Combine(_folder, "unpacked"));

        Assert.AreEqual(opens, new DocxWritingFormat().ReasonNotOpened(read.Document) is null);
    }

    [TestMethod]
    public async Task SavedAsOpened_EveryEntryIsTheBytesItWas()
    {
        var package = Package("report.docx");
        var opened = await DocxPackage.UnpackAsync(VirtualFileSystem.Instance, package, Path.Combine(_folder, "draft"));

        var saved = Path.Combine(_folder, "saved.docx");
        await DocxPackage.PackAsync(VirtualFileSystem.Instance, opened.Document, opened.Parts, opened.Folder, saved);

        var (was, now) = (Entries(package), Entries(saved));
        CollectionAssert.AreEquivalent(was.Keys.ToList(), now.Keys.ToList(), "every entry back, and no other");
        foreach (var (name, bytes) in was) CollectionAssert.AreEqual(bytes, now[name], $"{name} is the bytes it was");
    }

    [TestMethod]
    public async Task OnePartTypedIn_IsWrittenAsTheTextSays_EveryOtherAsTheBytesItWas()
    {
        var package = Package("report.docx");
        var opened = await DocxPackage.UnpackAsync(VirtualFileSystem.Instance, package, Path.Combine(_folder, "draft"));
        var edited = ContentDocument.Of(opened.Document.ToString().Replace("<w:t>Word 7</w:t>", "<w:t>Word seven</w:t>", StringComparison.Ordinal));

        var saved = Path.Combine(_folder, "saved.docx");
        await DocxPackage.PackAsync(VirtualFileSystem.Instance, edited, opened.Parts, opened.Folder, saved);

        var (was, now) = (Entries(package), Entries(saved));
        CollectionAssert.AreEqual(was["word/styles.xml"], now["word/styles.xml"], "a part nobody typed in keeps its bytes");
        CollectionAssert.AreEqual(Picture, now["word/media/image1.png"], "and so does a file it names");

        var document = now["word/document.xml"];
        CollectionAssert.AreEqual(new byte[] { 0xEF, 0xBB, 0xBF }, document[..3], "the part typed in keeps the mark it was read with");
        Assert.AreEqual(Body().Replace("<w:t>Word 7</w:t>", "<w:t>Word seven</w:t>", StringComparison.Ordinal), Encoding.UTF8.GetString(document[3..]),
                        "and is written as the text says, its line ends as they were");
    }

    [TestMethod]
    public async Task SavedOverItself_ThenAgainWithTheEditTakenBack_IsTheBytesItWasRead()
    {
        var package = Package("report.docx");
        var original = Entries(package);
        var opened = await DocxPackage.UnpackAsync(VirtualFileSystem.Instance, package, Path.Combine(_folder, "draft"));
        var edited = ContentDocument.Of(opened.Document.ToString().Replace("<w:t>Word 7</w:t>", "<w:t>Word seven</w:t>", StringComparison.Ordinal));

        await DocxPackage.PackAsync(VirtualFileSystem.Instance, edited, opened.Parts, opened.Folder, package);
        StringAssert.Contains(Encoding.UTF8.GetString(Entries(package)["word/document.xml"]), "Word seven", "written over the package it was read from");

        await DocxPackage.PackAsync(VirtualFileSystem.Instance, opened.Document, opened.Parts, opened.Folder, package);

        var again = Entries(package);
        foreach (var (name, bytes) in original) CollectionAssert.AreEqual(bytes, again[name], $"{name} is the bytes it was read from, not those the save before wrote");
    }
}
