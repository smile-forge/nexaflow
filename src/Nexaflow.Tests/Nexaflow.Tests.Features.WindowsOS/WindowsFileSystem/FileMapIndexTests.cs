using System;
using System.IO;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>What a file is offered is read from the mappings on disk, never from a saved index: an empty
/// <c>_index.bin</c> an earlier build left beside intact mappings once hid every built-in viewer.</summary>
[TestClass]
[DoNotParallelize]   // mutates the process-wide FileMapManager.Instance
[CoversNode("winfs-filemap-editor")]
public class FileMapIndexTests
{
    private string _dir = string.Empty;

    [TestInitialize]
    public void Init()
    {
        _dir = Path.Combine(TestTemp.Root, "nexa-filemap-index-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_dir, "filemap"));
    }

    [TestCleanup]
    public void Cleanup()
    { try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { } }

    [TestMethod]
    public void Initialize_IndexesTheMappingsOnDisk_WhateverIndexWasLeftBesideThem()
    {
        var filemap = Path.Combine(_dir, "filemap");
        var index   = Path.Combine(filemap, "_index.bin");
        File.WriteAllText(Path.Combine(filemap, "image.json"),
            "{ \"ExperienceId\": \"/image\", \"Criteria\": [ { \"Type\": \"Extension\", \"Value\": \"*.png\" } ] }");
        File.WriteAllText(index,
            "{ \"ByExtension\": {}, \"ByOptionalExtension\": {}, \"ByPerceivedType\": {}, \"ContentTypeRules\": [], " +
            "\"PathPatternRules\": [], \"MagicExtensions\": [], \"ByMagicNumber\": {} }");

        FileMapManager.Instance.Initialize(_dir);

        var ids = FileMapManager.Instance.GetExperiencesForFile(FileSubject.ByName(@"C:\x\picture.png"));
        Assert.IsTrue(ids.Contains("/image"), "a .png must reach the image viewer from its mapping, not the empty index");
        Assert.IsFalse(File.Exists(index), "the retired index file should be deleted");
    }
}
