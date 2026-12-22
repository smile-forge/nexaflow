using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Compressed.Handlers;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>The file explorer treating an archive like a folder: double-clicking navigates in, and the
/// VFS supplies the listing for the archive and its inner folders.</summary>
[TestClass]
[CoversNode("winfs-open-entry")]
[DoNotParallelize]   // OpenEntry consults the process-wide FileMapManager.Instance (the /archive mapping)
public class ArchiveBrowsingTests
{
    [ClassInitialize]
    public static void Init(TestContext _)
    {
        // "A .zip expands in place" is now a filemap decision (DefaultFileOpener.ExpandsInPlace →
        // FileMapManager /archive extension mapping), so the bundled defaults must be seeded.
        var dir = Path.Combine(TestTemp.Root, "nexa-browse-filemap-" + Guid.NewGuid().ToString("N"));
        FileMapManager.Instance.Initialize(baseDir: dir);
    }

    [TestMethod]
    public void NavigateInto_Zip_ListsTopLevel() => AsyncPump.Run(async () =>
    {
        using var fix = new Fixture();
        await fix.Vm.BrowseToAsync(fix.ZipPath);
        await fix.Vm.Model.Listing.EntriesLoaded;

        Assert.AreEqual(fix.ZipPath, fix.Vm.CurrentPath);
        var names = fix.Vm.Model.Listing.Entries.Select(e => e.Name).ToHashSet();
        CollectionAssert.AreEquivalent(new[] { "docs", "readme.txt" }, names.ToList());
        Assert.IsTrue(fix.Vm.Model.Listing.Entries.Single(e => e.Name == "docs").IsFolder);
        Assert.IsFalse(fix.Vm.Model.Listing.Entries.Single(e => e.Name == "readme.txt").IsFolder);
    });

    [TestMethod]
    public void NavigateInto_ZipSubfolder_ListsChildren() => AsyncPump.Run(async () =>
    {
        using var fix = new Fixture();
        await fix.Vm.BrowseToAsync(Path.Combine(fix.ZipPath, "docs"));
        await fix.Vm.Model.Listing.EntriesLoaded;

        var names = fix.Vm.Model.Listing.Entries.Select(e => e.Name).ToList();
        CollectionAssert.AreEqual(new[] { "guide.md" }, names);
    });

    [TestMethod]
    [CoversNode("file-pane-providers")]
    public void InsideAnArchive_EachFileSaysWhatItIsPackedDownTo_AfterThePanesOwnColumns() => AsyncPump.Run(async () =>
    {
        using var fix = new Fixture();
        await fix.Vm.BrowseToAsync(fix.ZipPath);
        await fix.Vm.Model.Listing.EntriesLoaded;

        var fields = fix.Vm.Model.Location.Folder!.Fields;
        CollectionAssert.AreEqual(new[] { WindowsFileSystemProvider.PackedField, WindowsFileSystemProvider.RatioField },
                                  fields.Select(f => f.Key).ToArray());
        Assert.IsTrue(fields.All(f => f.Place == FilePaneFieldPlace.Trailing && f.Sortable));

        var readme = fix.Vm.Model.Listing.Entries.Single(e => e.Name == "readme.txt");
        Assert.IsInstanceOfType<FilePaneMeasure>(readme.Facets[WindowsFileSystemProvider.PackedField]);
        Assert.IsFalse(fix.Vm.Model.Listing.Entries.Single(e => e.Name == "docs").Facets.ContainsKey(WindowsFileSystemProvider.PackedField),
                       "a folder is packed down to nothing of its own");
    });

    [TestMethod]
    public void OpenEntry_OnZipFile_NavigatesIn() => AsyncPump.Run(async () =>
    {
        using var fix = new Fixture();
        // Simulate the browser sitting in the real folder, then double-clicking the zip.
        var zipEntry = new FilePaneItem { Name = "a.zip", Path = fix.ZipPath };
        await fix.Vm.OpenEntryCommand.ExecuteAsync(zipEntry);
        await fix.Vm.Model.Listing.EntriesLoaded;

        Assert.AreEqual(fix.ZipPath, fix.Vm.CurrentPath);
        Assert.IsTrue(fix.Vm.Model.Listing.Entries.Any(e => e.Name == "readme.txt"));
    });

    private sealed class Fixture : IDisposable
    {
        public FileSystemViewModel Vm { get; }
        public string ZipPath { get; }
        private readonly string _dir;

        public Fixture()
        {
            _dir = Path.Combine(TestTemp.Root, "nexa-browse-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            ZipPath = Path.Combine(_dir, "a.zip");
            using (var zip = ZipFile.Open(ZipPath, ZipArchiveMode.Create))
            {
                Add(zip, "readme.txt", "top");
                Add(zip, "docs/guide.md", "guide");
            }

            var shell = Substitute.For<IShellServices>();
            var ai = Substitute.For<IAIService>();
            var vfs = new VirtualFileSystem();
            vfs.RegisterHandler(new ZipArchiveHandler());
            Vm = new FileBrowserRuntime(shell, ai, new Dictionary<Type, IFeatureConfig>(), vfs).Browse(_dir);
        }

        private static void Add(ZipArchive zip, string path, string body)
        {
            using var w = new StreamWriter(zip.CreateEntry(path).Open());
            w.Write(body);
        }

        public void Dispose()
        {
            try { Directory.Delete(_dir, recursive: true); } catch { }
        }
    }
}
