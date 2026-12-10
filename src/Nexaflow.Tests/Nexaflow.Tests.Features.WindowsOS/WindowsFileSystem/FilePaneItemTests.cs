using System.ComponentModel;
using Nexaflow.FilePane;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.IO.Common.Cloud;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// A row of a file pane as the list draws it: its type, size and time in words, a place's room and kind once its owner has
/// heard back from it, and a later reading of the same path taken on in place.
/// </summary>
[TestClass]
[CoversNode("winfs-filelist")]
public class FilePaneItemTests
{
    // ── TypeLabel ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void TypeLabel_IsWhatItsOwnerNamedItsKind()
    {
        var entry = new FilePaneItem { Name = "notes.txt", TypeName = "Text Document" };

        Assert.AreEqual("Text Document", entry.TypeLabel);
    }

    [TestMethod]
    public void TypeLabel_Place_IsWhatKindOfPlaceItIs()
    {
        var entry = new FilePaneItem { IsFolder = true, Place = new PlaceFacts() };
        entry.Place!.KindLabel = "Local Disk";

        Assert.AreEqual("Local Disk", entry.TypeLabel);
    }

    // ── SizeLabel ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void SizeLabel_Folder_Empty()
    {
        var entry = new FilePaneItem { IsFolder = true, Size = 4096 };

        Assert.AreEqual(string.Empty, entry.SizeLabel);
    }

    [TestMethod]
    public void SizeLabel_FileBytes_FormattedAsB()
    {
        var entry = new FilePaneItem { Size = 800 };

        Assert.AreEqual("800 B", entry.SizeLabel);
    }

    [TestMethod]
    public void SizeLabel_FileKb_FormattedAsKb()
    {
        var entry = new FilePaneItem { Size = 2048 };

        Assert.AreEqual("2.0 KB", entry.SizeLabel);
    }

    [TestMethod]
    public void SizeLabel_FileMb_FormattedAsMb()
    {
        var entry = new FilePaneItem { Size = 1024L * 1024 * 5 };

        Assert.AreEqual("5.0 MB", entry.SizeLabel);
    }

    [TestMethod]
    public void SizeLabel_Place_ZeroTotal_Empty()
    {
        var entry = new FilePaneItem { IsFolder = true, Place = new PlaceFacts() };

        Assert.AreEqual(string.Empty, entry.SizeLabel);
    }

    [TestMethod]
    public void SizeLabel_Place_ShowsUsedPercent()
    {
        var entry = new FilePaneItem { IsFolder = true, Place = new PlaceFacts() };
        entry.Place!.TotalBytes = 1024L * 1024 * 1024 * 100; // 100 GB
        entry.Place.UsedBytes   = 1024L * 1024 * 1024 * 50;  // 50 GB

        Assert.AreEqual(Str.Format("FilePane.Place.UsedFormat", SizeFormatter.FormatBytes(entry.Place.UsedBytes), 50.0),
                        entry.SizeLabel);
    }

    // ── ModifiedLabel ─────────────────────────────────────────────────────────

    [TestMethod]
    public void ModifiedLabel_Place_Empty()
    {
        var entry = new FilePaneItem { IsFolder = true, Place = new PlaceFacts(), Modified = DateTime.Now };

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
    public void APlacesUsedBytesSettled_FiresSizeLabelChange()
    {
        var entry = new FilePaneItem { IsFolder = true, Place = new PlaceFacts() };
        entry.Place!.TotalBytes = 1024L * 1024 * 1024;
        var fired = new List<string?>();
        ((INotifyPropertyChanged)entry).PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        entry.Place.UsedBytes = 512L * 1024 * 1024;

        CollectionAssert.Contains(fired, nameof(FilePaneItem.SizeLabel));
    }

    [TestMethod]
    public void APlacesKindSettled_FiresTypeLabelChange()
    {
        var entry = new FilePaneItem { IsFolder = true, Place = new PlaceFacts() };
        var fired = new List<string?>();
        ((INotifyPropertyChanged)entry).PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        entry.Place!.KindLabel = "Network Drive";

        CollectionAssert.Contains(fired, nameof(FilePaneItem.TypeLabel));
    }

    // ── TakeOn ────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("winfs-reload-in-place")]
    public void TakeOn_ANewReadingOfTheSameFile_IsTakenOn_AndEachChangeIsSaid()
    {
        var entry = new FilePaneItem { Name = "notes.txt", Path = @"C:\d\notes.txt", Size = 10, Modified = new DateTime(2026, 1, 1) };
        var said = new List<string?>();
        entry.PropertyChanged += (_, e) => said.Add(e.PropertyName);

        var took = entry.TakeOn(new FilePaneItem { Name = "Notes.txt", Path = @"C:\d\Notes.txt", Size = 2048, Modified = new DateTime(2026, 2, 2) });

        Assert.IsTrue(took);
        Assert.AreEqual(("Notes.txt", 2048L, new DateTime(2026, 2, 2)), (entry.Name, entry.Size, entry.Modified));
        CollectionAssert.IsSubsetOf(new[] { nameof(FilePaneItem.Name), nameof(FilePaneItem.SizeLabel), nameof(FilePaneItem.ModifiedLabel) }, said);
    }

    [TestMethod]
    [CoversNode("winfs-reload-in-place")]
    public void TakeOn_AFolderWhereAFileWas_CannotStandForIt()
    {
        var entry = new FilePaneItem { Name = "build", Path = @"C:\d\build", Size = 10 };

        Assert.IsFalse(entry.TakeOn(new FilePaneItem { Name = "build", Path = @"C:\d\build", IsFolder = true }));
        Assert.AreEqual(10, entry.Size, "and it is left as it was");
    }

    [TestMethod]
    [CoversNode("winfs-reload-in-place")]
    public void TakeOn_ANewReadingOfAPlace_SettlesTheFactsTheRowShows()
    {
        var entry = new FilePaneItem { Name = "C:", Path = @"C:\", IsFolder = true, Place = new PlaceFacts() };
        var facts = entry.Place!;

        var took = entry.TakeOn(new FilePaneItem
        {
            Name = "C:", Path = @"C:\", IsFolder = true,
            Place = new PlaceFacts { Status = PlaceStatus.Ready, TotalBytes = 100, UsedBytes = 40, KindLabel = "Local Disk" },
        });

        Assert.IsTrue(took);
        Assert.AreSame(facts, entry.Place, "the row keeps its facts, which the tree's node shares");
        Assert.AreEqual((PlaceStatus.Ready, 100L, 40L, "Local Disk"), (facts.Status, facts.TotalBytes, facts.UsedBytes, facts.KindLabel));
    }

    [TestMethod]
    [CoversNode("winfs-cloud-status")]
    public void TakeOn_AFileNowOnlyOnline_SaysItsNewSyncState()
    {
        var entry = new FilePaneItem
        {
            Name = "report.docx", Path = @"C:\cloud\report.docx",
            Facets = new Dictionary<string, object?> { [WindowsFileSystemProvider.CloudField] = CloudFileState.Available },
        };
        var said = new List<string?>();
        entry.PropertyChanged += (_, e) => said.Add(e.PropertyName);

        entry.TakeOn(new FilePaneItem
        {
            Name = "report.docx", Path = @"C:\cloud\report.docx",
            Facets = new Dictionary<string, object?> { [WindowsFileSystemProvider.CloudField] = CloudFileState.OnlineOnly },
        });

        Assert.AreEqual(CloudFileState.OnlineOnly, entry.Facets[WindowsFileSystemProvider.CloudField]);
        CollectionAssert.Contains(said, nameof(FilePaneItem.Facets));
    }

    [TestMethod]
    [CoversNode("winfs-cloud-status")]
    public void RecheckStatus_MovesTheRevisionOn_SoItsProviderIsAskedAgain()
    {
        var entry = new FilePaneItem { Name = "report.docx", Path = @"C:\cloud\report.docx" };
        var said = new List<string?>();
        entry.PropertyChanged += (_, e) => said.Add(e.PropertyName);

        entry.RecheckStatus();

        Assert.AreEqual(1, entry.StatusRevision);
        CollectionAssert.Contains(said, nameof(FilePaneItem.StatusRevision));
    }
}
