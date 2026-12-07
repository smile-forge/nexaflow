using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Nexaflow.Features.Compressed.Handlers;
using Nexaflow.Features.Compressed.Model;
using Nexaflow.IO.Common;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Compressed;

/// <summary>
/// The archive inspector's model, with no page over it: what an archive holds read into a tree (<see cref="ArchiveContents"/>), and
/// the archive read, checked and copied through the file system (<see cref="ArchiveFile"/>).
/// <para>
/// The tree is worth pinning on its own because the page trusts it: a folder the archive never records still has to appear above
/// the files in it, a folder reads as the total of what it holds, and folders come before files at every level.
/// </para>
/// </summary>
[TestClass]
[CoversNode("compressed-entry-tree")]
public class ArchiveModelTests
{
    private string _dir = string.Empty;
    private VirtualFileSystem _vfs = null!;

    [TestInitialize]
    public void Begin()
    {
        _dir = Path.Combine(TestTemp.Root, "nexa-cmodel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _vfs = new VirtualFileSystem();
        _vfs.RegisterHandler(new ZipArchiveHandler());
    }

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    /// <summary>A zip of <paramref name="entries"/> (path, body), stored deflated unless the body says otherwise.</summary>
    private string Zip(string name, params (string Path, string Body)[] entries)
    {
        var path = Path.Combine(_dir, name);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (entryPath, body) in entries)
        {
            using var w = new StreamWriter(zip.CreateEntry(entryPath).Open());
            w.Write(body);
        }
        return path;
    }

    private async Task<(ArchiveFile File, ArchiveContents Contents)> ReadAsync(string path)
    {
        var file = new ArchiveFile(path, _vfs);
        var contents = await file.ReadAsync();
        Assert.IsNotNull(contents, "a zip is recognised");
        return (file, contents);
    }

    // ── The tree ──────────────────────────────────────────────────────────────

    [TestMethod]
    public async Task AFolderTheArchiveNeverRecords_IsStillMadeAboveItsFiles()
    {
        var (_, contents) = await ReadAsync(Zip("a.zip", ("deep/er/file.txt", "x")));

        var deep = contents.Root.Children.Single();
        Assert.IsTrue(deep.IsFolder);
        Assert.AreEqual("deep", deep.Name);
        Assert.AreEqual(0, deep.Depth);
        var er = deep.Children.Single();
        Assert.AreEqual("deep/er", er.ArchivePath);
        Assert.AreEqual(1, er.Depth);
        Assert.AreEqual("deep/er/file.txt", er.Children.Single().ArchivePath);
    }

    [TestMethod]
    public async Task FoldersComeFirst_ThenByName_AtEveryLevel()
    {
        var (_, contents) = await ReadAsync(Zip("a.zip",
            ("b.txt", "1"), ("A.txt", "1"), ("zeta/x.txt", "1"), ("alpha/y.txt", "1"), ("alpha/sub/z.txt", "1"), ("alpha/a.txt", "1")));

        CollectionAssert.AreEqual(new[] { "alpha", "zeta", "A.txt", "b.txt" }, contents.Root.Children.Select(n => n.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "sub", "a.txt", "y.txt" },
            contents.Root.Children[0].Children.Select(n => n.Name).ToArray());
    }

    [TestMethod]
    public async Task AFolderReadsAsTheTotalOfWhatItHolds()
    {
        var (_, contents) = await ReadAsync(Zip("a.zip", ("docs/one.txt", "12345"), ("docs/sub/two.txt", "1234567890"), ("top.txt", "1")));

        var docs = contents.Root.Children.Single(n => n.Name == "docs");
        Assert.AreEqual(15, docs.Size, "five bytes beside it and ten a folder further down");
        Assert.AreEqual(docs.Children.Sum(c => c.CompressedSize), docs.CompressedSize);
        Assert.AreEqual(3, contents.FileCount, "folders are not files");
        Assert.AreEqual(16, contents.TotalSize);
    }

    [TestMethod]
    public async Task WhatIsSaved_IsAPercentage_AndNothingForAnEmptyArchive()
    {
        var (_, repetitive) = await ReadAsync(Zip("a.zip", ("big.txt", new string('a', 10_000))));
        Assert.IsTrue(repetitive.SavedPercent > 90, "ten thousand of one letter deflates to almost nothing");
        Assert.IsTrue(repetitive.Root.Children.Single().SavedPercent > 90);

        var (_, empty) = await ReadAsync(Zip("empty.zip"));
        Assert.IsNull(empty.SavedPercent, "nothing stored saves nothing — not 0%, and not a division by zero");
        Assert.AreEqual(string.Empty, empty.Outline(cap: 20));
    }

    [TestMethod]
    public void AnUnknownSize_ReadsAsNothing_NotAsZeroBytes()
    {
        Assert.AreEqual(string.Empty, ArchiveEntryNode.SizeText(-1));
        Assert.AreNotEqual(string.Empty, ArchiveEntryNode.SizeText(0));
    }

    // ── Finding ───────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("compressed-search")]
    public async Task Find_MatchesNameOrPath_InTheOrderTheTreeIsDrawn()
    {
        var (_, contents) = await ReadAsync(Zip("a.zip", ("readme.md", "x"), ("docs/guide.md", "x"), ("docs/notes.txt", "x")));

        var underDocs = contents.Find(SearchSyntax.ParseRequest("docs", [new GlobTermRecognizer()]));
        CollectionAssert.AreEqual(new[] { "docs", "docs/guide.md", "docs/notes.txt" }, underDocs.Select(n => n.ArchivePath).ToArray(),
            "the folder, and what is in it because its path runs through the folder");

        var markdown = contents.Find(SearchSyntax.ParseRequest("*.md", [new GlobTermRecognizer()]));
        CollectionAssert.AreEqual(new[] { "docs/guide.md", "readme.md" }, markdown.Select(n => n.ArchivePath).ToArray(),
            "a glob judges the name alone, and the tree's order is folders' contents first");
    }

    [TestMethod]
    public async Task At_FindsEntriesByPath_IgnoringCase()
    {
        var (_, contents) = await ReadAsync(Zip("a.zip", ("docs/Guide.md", "x"), ("top.txt", "x")));

        CollectionAssert.AreEqual(new[] { "docs/Guide.md" }, contents.At(["DOCS/guide.md", "not/here"]).Select(n => n.ArchivePath).ToArray());
        Assert.AreEqual(0, contents.At([]).Count);
    }

    [TestMethod]
    public async Task Listing_NarrowsToAPrefix_EitherSlash()
    {
        var (_, contents) = await ReadAsync(Zip("a.zip", ("readme.txt", "x"), ("docs/guide.md", "x")));

        CollectionAssert.AreEqual(new[] { "docs/guide.md" }, contents.Listing("\\docs").Select(e => e.Name.Replace('\\', '/')).ToArray());
        Assert.AreEqual(2, contents.Listing(null).Count);
    }

    [TestMethod]
    [CoversNode("compressed-ai-context")]
    public async Task Outline_ListsTheTopLevel_CappedWithTheRestCounted()
    {
        var entries = Enumerable.Range(0, 5).Select(i => ($"f{i}.txt", "x")).Append(("docs/a.txt", "x")).ToArray();
        var (_, contents) = await ReadAsync(Zip("a.zip", entries));

        var outline = contents.Outline(cap: 3).Split('\n');
        Assert.AreEqual(4, outline.Length, "three entries and the line that counts the rest");
        StringAssert.StartsWith(outline[0].Trim(), "docs/", "a folder is marked as one, and comes first");
        StringAssert.Contains(outline[^1], "3 more");
    }

    // ── The archive on disk ───────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("compressed-test")]
    public async Task Check_ReadsEveryFileBack()
    {
        var (file, contents) = await ReadAsync(Zip("a.zip", ("a.txt", "1"), ("b/c.txt", "2")));

        var integrity = await file.CheckAsync(contents);

        Assert.AreEqual(new ArchiveIntegrity(2, 0), integrity);
        Assert.AreEqual(2, integrity.Total);
    }

    [TestMethod]
    [CoversNode("compressed-ai-act")]
    public async Task ReadText_SaysWhyAnEntryWasNotRead()
    {
        var path = Path.Combine(_dir, "mixed.zip");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("text.txt").Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)))
                w.Write("héllo");
            using (var s = zip.CreateEntry("blob.bin").Open()) s.Write([1, 0, 2, 0]);
            using (var w = new StreamWriter(zip.CreateEntry("big.txt").Open())) w.Write(new string('a', 2_000));
        }
        var (file, contents) = await ReadAsync(path);

        var text = await file.ReadTextAsync(contents, "/text.txt", maxBytes: 1_000);
        Assert.AreEqual(ArchiveEntryReadKind.Text, text.Kind);
        Assert.AreEqual("héllo", text.Text, "the BOM is dropped, so it does not surface as a stray character");
        Assert.AreEqual("text.txt", text.Path);

        Assert.AreEqual(ArchiveEntryReadKind.Binary, (await file.ReadTextAsync(contents, "blob.bin", 1_000)).Kind);
        Assert.AreEqual(ArchiveEntryReadKind.TooLarge, (await file.ReadTextAsync(contents, "big.txt", 1_000)).Kind);
        Assert.AreEqual(ArchiveEntryReadKind.Missing, (await file.ReadTextAsync(contents, "nope.txt", 1_000)).Kind);
    }

    [TestMethod]
    [CoversNode("compressed-convert")]
    public async Task ConvertTargets_NeverOfferItsOwnFormat_AndAStreamOnlyForOneFile()
    {
        var (one, oneContents) = await ReadAsync(Zip("one.zip", ("a.txt", "1")));
        var (two, twoContents) = await ReadAsync(Zip("two.zip", ("a.txt", "1"), ("b.txt", "2")));

        // The VFS here writes only zip, so the targets narrow to what it can create — and never to the archive's own format.
        Assert.IsFalse(one.ConvertTargets(oneContents.FileCount).Contains("zip"));
        Assert.IsFalse(two.ConvertTargets(twoContents.FileCount).Any(f => f is "gz" or "bz2" or "zst" or "lz4" or "br"),
            "a single-stream codec cannot hold two files");
    }

    [TestMethod]
    public void EntryPath_IsTheArchivePathWithTheEntryBeneathIt()
    {
        var file = new ArchiveFile(Path.Combine(_dir, "a.zip"), _vfs);

        Assert.AreEqual(Path.Combine(_dir, "a.zip", "docs", "guide.md"), file.EntryPath("docs/guide.md"));
        Assert.AreEqual("a", file.Stem);
    }
}
