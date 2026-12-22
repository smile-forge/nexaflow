using System.IO;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Shell;
using Nexaflow.Tests.Features.WindowsFileSystem.Model;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// The rows this computer's own places list, as their provider makes them: each typed as Explorer's Type column names its kind.
/// </summary>
[TestClass]
[CoversNode("winfs-filelist")]
public class WindowsFileSystemProviderTests
{
    private string _scratch = string.Empty;

    [TestInitialize]
    public void CreateScratch()
    {
        _scratch = ModelHarness.Scratch();
        Directory.CreateDirectory(Path.Combine(_scratch, "docs"));
        File.WriteAllText(Path.Combine(_scratch, "notes.txt"), "n");
        File.WriteAllText(Path.Combine(_scratch, "Makefile"), "m");
    }

    [TestCleanup]
    public void RemoveScratch() { try { Directory.Delete(_scratch, recursive: true); } catch { } }

    private async Task<FilePaneItem> RowAsync(string name)
    {
        var runtime = new FileBrowserRuntime(ModelHarness.Shell(), Substitute.For<IAIService>(), new Dictionary<Type, IFeatureConfig>(), VirtualFileSystem.Instance);
        var folder  = await runtime.Disks.OpenFolderAsync(_scratch, CancellationToken.None);
        Assert.IsNotNull(folder, "a folder on this disk opens");

        var rows = new List<FilePaneItem>();
        await foreach (var row in runtime.Disks.ListAsync(folder, FilePaneRead.Browse, CancellationToken.None)) rows.Add(row);
        return rows.Single(r => r.Name == name);
    }

    [TestMethod]
    public void AFolder_IsTypedAsTheShellNamesAFolder() => AsyncPump.Run(async () =>
    {
        var row = await RowAsync("docs");

        Assert.AreEqual(NativeBinding.FileTypes.NameFor(string.Empty, isFolder: true), row.TypeLabel);
        Assert.IsFalse(string.IsNullOrWhiteSpace(row.TypeLabel));
    });

    [TestMethod]
    public void AFile_IsTypedAsTheShellNamesItsKind_AsExplorerShowsIt() => AsyncPump.Run(async () =>
    {
        var row = await RowAsync("notes.txt");

        Assert.AreEqual(NativeBinding.FileTypes.NameFor(".txt", isFolder: false), row.TypeLabel);
        Assert.AreNotEqual("TXT", row.TypeLabel);
    });

    [TestMethod]
    public void AFileWithNoExtension_IsTypedAsTheShellNamesAPlainFile() => AsyncPump.Run(async () =>
    {
        var row = await RowAsync("Makefile");

        Assert.AreEqual(NativeBinding.FileTypes.NameFor(string.Empty, isFolder: false), row.TypeLabel);
        Assert.IsFalse(string.IsNullOrWhiteSpace(row.TypeLabel));
    });
}
