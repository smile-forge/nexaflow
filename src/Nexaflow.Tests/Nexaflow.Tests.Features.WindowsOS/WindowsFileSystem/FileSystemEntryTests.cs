using System.ComponentModel;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.IO.Common.Cloud;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Localization.Formatting;
using Nexaflow.Localization;
using Nexaflow.IO.Common.Shell;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

[TestClass]
[CoversNode("winfs-filelist")]
public class FileSystemEntryTests
{
    // ── TypeLabel ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void TypeLabel_Directory_IsTheShellsNameForAFolder()
    {
        var entry = new FilePaneItem { Name = "docs", IsDirectory = true };

        Assert.AreEqual(ShellFileTypes.NameFor(string.Empty, isFolder: true), entry.TypeLabel);
        Assert.IsFalse(string.IsNullOrWhiteSpace(entry.TypeLabel));
    }

    [TestMethod]
    public void TypeLabel_Drive_ReturnsDriveKindLabel()
    {
        var entry = new FilePaneItem { IsThisPcItem = true };
        entry.DriveKindLabel = "Local Disk";

        Assert.AreEqual("Local Disk", entry.TypeLabel);
    }

    [TestMethod]
    public void TypeLabel_File_IsTheShellsNameForItsKind_AsExplorerShowsIt()
    {
        var entry = new FilePaneItem { Name = "notes.txt" };

        Assert.AreEqual(ShellFileTypes.NameFor(".txt", isFolder: false), entry.TypeLabel);
        Assert.AreNotEqual("TXT", entry.TypeLabel);
    }

    [TestMethod]
    public void TypeLabel_FileNoExtension_IsTheShellsNameForAPlainFile()
    {
        var entry = new FilePaneItem { Name = "Makefile" };

        Assert.AreEqual(ShellFileTypes.NameFor(string.Empty, isFolder: false), entry.TypeLabel);
        Assert.IsFalse(string.IsNullOrWhiteSpace(entry.TypeLabel));
    }

    // ── SizeLabel ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void SizeLabel_Directory_Empty()
    {
        var entry = new FilePaneItem { IsDirectory = true };

        Assert.AreEqual(string.Empty, entry.SizeLabel);
    }

    [TestMethod]
    public void SizeLabel_FileBytes_FormattedAsB()
    {
        var entry = new FilePaneItem { SizeBytes = 800 };

        Assert.AreEqual("800 B", entry.SizeLabel);
    }

    [TestMethod]
    public void SizeLabel_FileKb_FormattedAsKb()
    {
        var entry = new FilePaneItem { SizeBytes = 2048 };

        Assert.AreEqual("2.0 KB", entry.SizeLabel);
    }

    [TestMethod]
    public void SizeLabel_FileMb_FormattedAsMb()
    {
        var entry = new FilePaneItem { SizeBytes = 1024L * 1024 * 5 };

        Assert.AreEqual("5.0 MB", entry.SizeLabel);
    }

    [TestMethod]
    public void SizeLabel_Drive_ZeroTotal_Empty()
    {
        var entry = new FilePaneItem { IsThisPcItem = true };

        Assert.AreEqual(string.Empty, entry.SizeLabel);
    }

    [TestMethod]
    public void SizeLabel_Drive_ShowsUsedPercent()
    {
        var entry = new FilePaneItem { IsThisPcItem = true };
        entry.DriveTotalBytes = 1024L * 1024 * 1024 * 100; // 100 GB
        entry.DriveUsedBytes  = 1024L * 1024 * 1024 * 50;  // 50 GB

        Assert.AreEqual(Str.Format("WindowsFileSystem.Entry.DriveUsedFormat", SizeFormatter.FormatBytes(entry.DriveUsedBytes), 50.0),
                        entry.SizeLabel);
    }

    // ── ModifiedLabel ─────────────────────────────────────────────────────────

    [TestMethod]
    public void ModifiedLabel_Drive_Empty()
    {
        var entry = new FilePaneItem { IsThisPcItem = true, Modified = DateTime.Now };

        Assert.AreEqual(string.Empty, entry.ModifiedLabel);
    }

    [TestMethod]
    public void ModifiedLabel_MinValue_Empty()
    {
        var entry = new FilePaneItem { Modified = DateTime.MinValue };

        Assert.AreEqual(string.Empty, entry.ModifiedLabel);
    }

    [TestMethod]
    public void ModifiedLabel_ValidDate_Formatted()
    {
        var entry = new FilePaneItem { Modified = new DateTime(2024, 6, 15, 14, 30, 0) };

        Assert.AreEqual("2024-06-15 14:30", entry.ModifiedLabel);
    }

    // ── PropertyChanged ───────────────────────────────────────────────────────

    [TestMethod]
    public void DriveUsedBytes_Set_FiresSizeLabelChange()
    {
        var entry  = new FilePaneItem { IsThisPcItem = true };
        entry.DriveTotalBytes = 1024L * 1024 * 1024;
        var fired  = new List<string?>();
        ((INotifyPropertyChanged)entry).PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        entry.DriveUsedBytes = 512L * 1024 * 1024;

        CollectionAssert.Contains(fired, nameof(FilePaneItem.SizeLabel));
    }

    [TestMethod]
    public void DriveKindLabel_Set_FiresTypeLabelChange()
    {
        var entry = new FilePaneItem { IsThisPcItem = true };
        var fired = new List<string?>();
        ((INotifyPropertyChanged)entry).PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        entry.DriveKindLabel = "Network Drive";

        CollectionAssert.Contains(fired, nameof(FilePaneItem.TypeLabel));
    }

    // ── TakeOn ────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("winfs-reload-in-place")]
    public void TakeOn_ANewReadingOfTheSameFile_IsTakenOn_AndEachChangeIsSaid()
    {
        var entry = new FilePaneItem { Name = "notes.txt", FullPath = @"C:\d\notes.txt", SizeBytes = 10, Modified = new DateTime(2026, 1, 1) };
        var said = new List<string?>();
        entry.PropertyChanged += (_, e) => said.Add(e.PropertyName);

        var took = entry.TakeOn(new FilePaneItem { Name = "Notes.txt", FullPath = @"C:\d\Notes.txt", SizeBytes = 2048, Modified = new DateTime(2026, 2, 2) });

        Assert.IsTrue(took);
        Assert.AreEqual(("Notes.txt", 2048L, new DateTime(2026, 2, 2)), (entry.Name, entry.SizeBytes, entry.Modified));
        CollectionAssert.IsSubsetOf(new[] { nameof(FilePaneItem.Name), nameof(FilePaneItem.SizeLabel), nameof(FilePaneItem.ModifiedLabel) }, said);
    }

    [TestMethod]
    [CoversNode("winfs-reload-in-place")]
    public void TakeOn_AFolderWhereAFileWas_CannotStandForIt()
    {
        var entry = new FilePaneItem { Name = "build", FullPath = @"C:\d\build", SizeBytes = 10 };

        Assert.IsFalse(entry.TakeOn(new FilePaneItem { Name = "build", FullPath = @"C:\d\build", IsDirectory = true }));
        Assert.AreEqual(10, entry.SizeBytes, "and it is left as it was");
    }

    [TestMethod]
    [CoversNode("winfs-cloud-status")]
    public void TakeOn_AFileNowOnlyOnline_SaysItsNewSyncState()
    {
        var entry = new FilePaneItem { Name = "report.docx", FullPath = @"C:\cloud\report.docx", CloudState = CloudFileState.Available };
        var said = new List<string?>();
        entry.PropertyChanged += (_, e) => said.Add(e.PropertyName);

        entry.TakeOn(new FilePaneItem { Name = "report.docx", FullPath = @"C:\cloud\report.docx", CloudState = CloudFileState.OnlineOnly });

        Assert.AreEqual(CloudFileState.OnlineOnly, entry.CloudState);
        CollectionAssert.Contains(said, nameof(FilePaneItem.CloudState));
    }

    [TestMethod]
    [CoversNode("winfs-cloud-status")]
    public void RecheckStatus_MovesTheRevisionOn_SoItsProviderIsAskedAgain()
    {
        var entry = new FilePaneItem { Name = "report.docx", FullPath = @"C:\cloud\report.docx" };
        var said = new List<string?>();
        entry.PropertyChanged += (_, e) => said.Add(e.PropertyName);

        entry.RecheckStatus();

        Assert.AreEqual(1, entry.StatusRevision);
        CollectionAssert.Contains(said, nameof(FilePaneItem.StatusRevision));
    }
}
