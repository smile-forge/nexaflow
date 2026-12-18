using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.Web;
using Nexaflow.Features.Web.Model;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Web;

/// <summary>
/// A workspace's downloads: each goes straight to its download folder under a name free there — or where the person picks, when it
/// asks each time — and is listed, latest first, with its progress; one that comes or fails is told of, one cancelled is not; the
/// finished are cleared off the list, their files staying; and what a site names a file is made a safe name here.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("web-downloads")]
public class WebDownloadsTests
{
    private string _folder = null!;
    private IShellServices _shell = null!;

    [TestInitialize]
    public void Setup()
    {
        _folder = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "nexaflow-webdownloads-" + Guid.NewGuid().ToString("N"))).FullName;
        _shell  = Substitute.For<IShellServices>();
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); } catch { }
    }

    private WebDownloads Downloads(WebConfig? config = null) => new(config ?? new WebConfig(), _shell, () => _folder);

    [TestMethod]
    public void ASitesName_IsMadeASafeFileName_AndASecondCopyIsNumbered()
    {
        Assert.AreEqual("report.pdf", DownloadFileNames.Safe("report.pdf"));
        Assert.AreEqual("a_b.txt", DownloadFileNames.Safe("a:b.txt"), "a character no file name may hold");
        Assert.AreEqual("evil.exe", DownloadFileNames.Safe(@"..\..\evil.exe"), "never a folder of its own choosing");
        Assert.AreEqual(DownloadFileNames.Unnamed, DownloadFileNames.Safe("  ..  "));

        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.Combine(_folder, "r.pdf"), Path.Combine(_folder, "r (1).pdf") };
        Assert.AreEqual(Path.Combine(_folder, "r (2).pdf"), DownloadFileNames.Free(_folder, "r.pdf", taken.Contains));
        Assert.AreEqual(Path.Combine(_folder, "s.pdf"), DownloadFileNames.Free(_folder, "s.pdf", taken.Contains));
    }

    [TestMethod]
    public async Task ADownload_GoesToTheFolder_UnderAFreeName_AndIsListedWithItsProgress()
    {
        File.WriteAllText(Path.Combine(_folder, "data.csv"), "already here");
        var downloads = Downloads();
        var request = new FakeRequest("data.csv", total: 200);

        await downloads.StartAsync(request);

        Assert.AreEqual(Path.Combine(_folder, "data (1).csv"), request.SavedTo, "the file already there is left alone");
        var download = downloads.Items.Single();
        Assert.IsTrue(downloads.HasAny);
        Assert.IsTrue(downloads.AnyRunning);
        Assert.IsTrue(download.IsRunning);
        Assert.IsFalse(download.OpenCommand.CanExecute(null), "nothing to open until it has come");

        request.Transfer.Advance(50);
        Assert.AreEqual(0.25, download.Progress, 0.001);
        Assert.IsTrue(download.SizeKnown);

        request.Transfer.End(WebDownloadState.Done);
        Assert.IsTrue(download.IsDone);
        Assert.IsFalse(downloads.AnyRunning);
        Assert.IsTrue(download.OpenCommand.CanExecute(null));
        _shell.Received(1).ShowNotification(Arg.Any<string>());
    }

    [TestMethod]
    public async Task TwoDownloadsOfOneName_AtOnce_GetTwoNames()
    {
        var downloads = Downloads();
        var first = new FakeRequest("x.zip");
        var second = new FakeRequest("x.zip");

        await downloads.StartAsync(first);
        await downloads.StartAsync(second);

        Assert.AreNotEqual(first.SavedTo, second.SavedTo, "the first has no file yet, but its name is taken");
        Assert.AreSame(downloads.Items[0].Path, second.SavedTo, "the latest first");
    }

    [TestMethod]
    public async Task OneCancelled_IsNotToldOf_OneFailed_Is_AndClearingKeepsOnlyThoseRunning()
    {
        var downloads = Downloads();
        var cancelled = new FakeRequest("a.bin");
        var failed    = new FakeRequest("b.bin");
        var running   = new FakeRequest("c.bin");
        await downloads.StartAsync(cancelled);
        await downloads.StartAsync(failed);
        await downloads.StartAsync(running);

        downloads.Items.Single(d => d.Path == cancelled.SavedTo).CancelCommand.Execute(null);
        failed.Transfer.End(WebDownloadState.Failed);

        Assert.IsTrue(cancelled.Transfer.WasCancelled);
        _shell.Received(1).ShowNotification(Arg.Any<string>());

        downloads.ClearFinishedCommand.Execute(null);
        Assert.AreEqual(running.SavedTo, downloads.Items.Single().Path);
    }

    [TestMethod]
    public async Task AWorkspaceThatAsks_SavesWherePicked_AndPickingNowhere_Declines()
    {
        var downloads = Downloads(new WebConfig { AskWhereToSave = true });
        var picked = Path.Combine(_folder, "mine.pdf");
        _shell.PickSaveFileAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<string?>(), Arg.Any<long>(), Arg.Any<FileReach>())
              .Returns(Task.FromResult<string?>(picked), Task.FromResult<string?>(null));

        var kept = new FakeRequest("paper.pdf");
        var dropped = new FakeRequest("paper.pdf");
        await downloads.StartAsync(kept);
        await downloads.StartAsync(dropped);

        Assert.AreEqual(picked, kept.SavedTo);
        Assert.IsTrue(dropped.Declined);
        Assert.AreEqual(1, downloads.Items.Count);
    }

    [TestMethod]
    public void TheFolderSet_IsUsed_AndOneThatIsNoFullPath_FallsBackToDownloads()
    {
        Assert.AreEqual(@"D:\Incoming", new WebConfig { DownloadFolder = @"D:\Incoming" }.DownloadFolderPath(() => _folder));
        Assert.AreEqual(_folder, new WebConfig { DownloadFolder = "relative" }.DownloadFolderPath(() => _folder));
        Assert.AreEqual(_folder, new WebConfig().DownloadFolderPath(() => _folder));
    }

    private sealed class FakeRequest(string name, long? total = null) : IWebDownloadRequest
    {
        public Uri Source { get; } = new("https://files.example/" + name);
        public string SuggestedName => name;
        public long? TotalBytes => total;
        public string? SavedTo { get; private set; }
        public bool Declined { get; private set; }
        public FakeTransfer Transfer { get; } = new(total);

        public IWebDownloadTransfer SaveTo(string path)
        {
            SavedTo = path;
            return Transfer;
        }

        public void Decline() => Declined = true;
    }

    private sealed class FakeTransfer(long? total) : IWebDownloadTransfer
    {
        public long Received { get; private set; }
        public long? Total => total;
        public WebDownloadState State { get; private set; } = WebDownloadState.Running;
        public bool WasCancelled { get; private set; }
        public event Action? Changed;

        public void Advance(long bytes)
        {
            Received += bytes;
            Changed?.Invoke();
        }

        public void End(WebDownloadState state)
        {
            State = state;
            Changed?.Invoke();
        }

        public void Cancel()
        {
            WasCancelled = true;
            End(WebDownloadState.Cancelled);
        }
    }
}
