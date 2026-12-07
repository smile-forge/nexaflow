using System.IO.Compression;
using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Compressed.Codecs;
using Nexaflow.Features.Compressed.Handlers;
using Nexaflow.Features.Compressed.SecureZip;
using Nexaflow.Features.Compressed.ViewModels;
using Nexaflow.Features.Compressed.Views;
using Nexaflow.IO.Common;
using Nexaflow.Search;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The archive inspector as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names
/// carries its AutomationId, the entries are the grid's rows and a row is opened by the grid's own activation or by its chevron, a
/// "?" hit is washed apart from the folders above it, the choice card lists levels or badges as asked, and the password is typed into
/// a bound box that Enter submits and that holds nothing once it closes.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("compressed-ui")]
public class CompressedViewTests
{
    /// <summary>The process-wide file system the shell gives a page. Named in full: the shell also brings DiscUtils, whose disc file
    /// system has the same name.</summary>
    private static Nexaflow.IO.Common.VirtualFileSystem Vfs => Nexaflow.IO.Common.VirtualFileSystem.Instance;

    private string _folder = string.Empty;

    /// <summary>The formats the shell's catalog would bring: zip, read and written in place, and tar and gzip, which an archive can be
    /// converted to.</summary>
    [ClassInitialize]
    public static void Formats(TestContext context)
    {
        Vfs.RegisterHandler(new ZipArchiveHandler());
        Vfs.RegisterHandler(new Nexaflow.Features.Compressed.SharpCompress.SharpCompressHandler());
        Vfs.RegisterCodec(new GzipCodec());
    }

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("compressedview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>A zip holding a folder with a file, a folder inside it, and a file at the top.</summary>
    private string Sample()
    {
        var path = Path.Combine(_folder, "sample.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var entry in new[] { "readme.txt", "docs/guide.md", "docs/img/logo.txt" })
        {
            using var w = new StreamWriter(zip.CreateEntry(entry).Open());
            w.Write("body of " + entry);
        }
        return path;
    }

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>()).Returns(call => call.Arg<Func<Task<SearchOutcome>>>()());
        shell.DiscoverImplementations<IArchiveEncryptor>().Returns([typeof(SecureZipEncryptor)]);
        return shell;
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>Turns the dispatcher until <paramref name="done"/> holds — so many turns of it, not so much time.</summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var turn = 0; turn < 200 && !done(); turn++)
        {
            await Task.Delay(10);
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    private static async Task<(CompressedViewModel Page, CompressedView View, Window Window)> OpenAsync(string path, IShellServices? shell = null)
    {
        var page = new CompressedViewModel(path, shell ?? Shell(), Vfs);
        await page.Loaded;
        var view = new CompressedView(page);
        var window = Show(view);
        return (page, view, window);
    }

    private static IEnumerable<T> All<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>()
            .Where(c => c.IsEffectivelyVisible && AutomationProperties.GetAutomationId(c) == automationId);

    private static T Named<T>(Control root, string automationId) where T : Control => All<T>(root, automationId).First();

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    /// <summary>The chevron on <paramref name="row"/>'s row — the grid draws its rows in whatever order it makes them.</summary>
    private static Button ChevronOf(Control view, ArchiveNode row) =>
        All<Button>(view, "Compressed_RowExpand").Single(b => ReferenceEquals(b.DataContext, row));

    /// <summary>Presses <paramref name="button"/> as UI Automation does — the way a journey presses it.</summary>
    private static void Invoke(Button button) =>
        ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!).Invoke();

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(CompressedView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(CompressedViewModel));

    [TestMethod]
    [CoversNode("compressed-actionbar")]
    public void EveryControlTheJourneyNames_IsOnThePage() => HeadlessShell.RunAsync(async () =>
    {
            var (_, view, window) = await OpenAsync(Sample());

            var ids = Ids(view);
            foreach (var id in new[]
                     {
                         "CompressedView", "Compressed_EntryList", "Compressed_RowExpand", "Compressed_EntryCount", "Compressed_SignatureText",
                         "Compressed_Status", "Compressed_Extract", "Compressed_AddFile", "Compressed_Test", "Compressed_Encrypt",
                         "Compressed_Decrypt", "Compressed_Sign", "Compressed_Verify", "Compressed_Recompress", "Compressed_Convert",
                     })
                Assert.IsTrue(ids.Contains(id), $"{id} is on the page");

            Assert.IsFalse(ids.Contains("Compressed_PasswordCancel"), "the cards are closed until an action raises one");
            Assert.IsFalse(Named<Button>(view, "Compressed_Verify").IsEffectivelyEnabled, "Sig Check needs a signature to check");
            Assert.IsTrue(Named<Button>(view, "Compressed_Extract").IsEffectivelyEnabled);
            window.Close();
    });

    [TestMethod]
    [CoversNode("compressed-metadata-pane")]
    public void TheFactsPane_SaysWhatTheArchiveIs() => HeadlessShell.RunAsync(async () =>
    {
            var (page, view, window) = await OpenAsync(Sample());

            Assert.AreEqual(page.EntryCountText, Named<TextBlock>(view, "Compressed_EntryCount").Text);
            StringAssert.Contains(page.EntryCountText, "3");
            Assert.AreEqual(page.SignatureText, Named<SelectableTextBlock>(view, "Compressed_SignatureText").Text);
            window.Close();
    });

    [TestMethod]
    [CoversNode("compressed-entry-tree")]
    public void TheEntriesAreTheGridsRows_AndTheChevronOpensAFolder() => HeadlessShell.RunAsync(async () =>
    {
            var (page, view, window) = await OpenAsync(Sample());
            var grid = Named<NexaGrid>(view, "Compressed_EntryList");

            // The first level opens itself: docs, what is in it, and the file beside it.
            CollectionAssert.AreEqual(new[] { "docs", "docs/img", "docs/guide.md", "readme.txt" },
                                      page.VisibleRows.Select(r => r.ArchivePath).ToArray());
            Assert.AreSame(page.VisibleRows, grid.ItemsSource);

            // docs' chevron shuts the folder, and pressing it again opens it.
            var docs = page.VisibleRows.Single(r => r.ArchivePath == "docs");
            Invoke(ChevronOf(view, docs));
            Settle(window);
            CollectionAssert.AreEqual(new[] { "docs", "readme.txt" }, page.VisibleRows.Select(r => r.ArchivePath).ToArray());
            Assert.IsTrue(ChevronOf(view, docs).Classes.Contains("open") is false, "the chevron points the way the folder is");

            Invoke(ChevronOf(view, docs));
            Settle(window);
            Assert.IsTrue(page.VisibleRows.Any(r => r.ArchivePath == "docs/guide.md"));

            // A file has no chevron: only docs and docs/img hold anything.
            Assert.AreEqual(2, All<Button>(view, "Compressed_RowExpand").Count());
            window.Close();
    });

    [TestMethod]
    [CoversNode("compressed-open-inner-file")]
    public void ActivatingARow_OpensAFolderOrTheFileInItsOwnViewer() => HeadlessShell.RunAsync(async () =>
    {
            var shell = Shell();
            var path = Sample();
            var (page, view, window) = await OpenAsync(path, shell);
            var grid = Named<NexaGrid>(view, "Compressed_EntryList");

            Assert.AreSame(page.ActivateRowCommand, grid.RowActivatedCommand, "a double-click or Enter on a row is the page's to answer");

            var readme = page.VisibleRows.Single(r => r.ArchivePath == "readme.txt");
            grid.RowActivatedCommand!.Execute(readme);
            shell.Received(1).HandleObject(Path.Combine(path, "readme.txt"));

            var docs = page.VisibleRows.Single(r => r.ArchivePath == "docs");
            grid.RowActivatedCommand.Execute(docs);
            Settle(window);
            Assert.IsFalse(docs.IsExpanded);
            window.Close();
    });

    [TestMethod]
    [CoversNode("compressed-search")]
    public void ASearchHit_IsWashed_ApartFromTheFolderAboveIt() => HeadlessShell.RunAsync(async () =>
    {
            var (page, view, window) = await OpenAsync(Sample());

            await page.SearchAsync(SearchSyntax.ParseRequest("guide", [new GlobTermRecognizer()]), display: true, default);
            Settle(window);

            var washed = view.GetVisualDescendants().OfType<Panel>()
                .Where(p => p.Classes.Contains("cell") && p.Classes.Contains("hit"))
                .Select(p => ((ArchiveNode)p.DataContext!).ArchivePath)
                .ToHashSet();
            CollectionAssert.AreEquivalent(new[] { "docs/guide.md" }, washed.ToArray(), "the hit, and not docs, which is only on the way to it");
            Assert.IsTrue(Ids(view).Contains("Compressed_SearchClear"), "the chip offers to clear it");
            window.Close();
    });

    [TestMethod]
    [CoversNode("compressed-overlays")]
    public void TheChoiceCard_ListsTheLevels_OrTheFormatsAsBadges() => HeadlessShell.RunAsync(async () =>
    {
            var (page, view, window) = await OpenAsync(Sample());

            Invoke(Named<Button>(view, "Compressed_Recompress"));
            Settle(window);
            Assert.AreEqual(4, All<Button>(view, "Compressed_RecompressOption").Count(), "Store, Fast, Optimal, Smallest");
            Assert.AreEqual(0, All<Button>(view, "Compressed_ConvertOption").Count());

            Invoke(Named<Button>(view, "Compressed_ChoiceCancel"));
            Settle(window);
            Assert.IsFalse(page.ChoiceVisible);
            Assert.IsFalse(Ids(view).Contains("Compressed_ChoiceCancel"));

            Invoke(Named<Button>(view, "Compressed_Convert"));
            Settle(window);
            Assert.AreEqual(page.ChoiceOptions.Count, All<Button>(view, "Compressed_ConvertOption").Count());
            Assert.AreEqual(0, All<Button>(view, "Compressed_RecompressOption").Count());

            window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Settle(window);
            Assert.IsFalse(page.ChoiceVisible, "Escape backs out of the card");
            window.Close();
    });

    [TestMethod]
    [CoversNode("compressed-overlays")]
    [CoversNode("compressed-encrypt")]
    public void ThePassword_IsTypedIntoAMaskedBox_AndEnterSubmitsIt() => HeadlessShell.RunAsync(async () =>
    {
            var path = Sample();
            var (page, view, window) = await OpenAsync(path);

            Invoke(Named<Button>(view, "Compressed_Encrypt"));
            Settle(window);
            var box = Named<TextBox>(view, "Compressed_PasswordEntry");
            Assert.AreNotEqual(default, box.PasswordChar, "what is typed is not shown");
            Assert.IsTrue(Ids(view).Contains("Compressed_PasswordOk"));

            box.Focus();
            window.KeyTextInput("s3cret");
            Settle(window);
            Assert.AreEqual("s3cret", page.Password);

            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Until(window, () => !page.IsBusy && Directory.GetFiles(_folder, "*.zip").Length == 2, "Enter encrypts a copy beside the archive");

            Assert.IsFalse(page.PasswordVisible);
            Assert.AreEqual(string.Empty, page.Password, "the password is not held once the card is closed");
            Assert.AreEqual(string.Empty, box.Text);
            window.Close();
    });

    [TestMethod]
    [CoversNode("compressed-overlays")]
    public void CancellingThePasswordCard_ForgetsWhatWasTyped() => HeadlessShell.RunAsync(async () =>
    {
            var (page, view, window) = await OpenAsync(Sample());

            Invoke(Named<Button>(view, "Compressed_Encrypt"));
            Settle(window);
            Named<TextBox>(view, "Compressed_PasswordEntry").Focus();
            window.KeyTextInput("half");
            Settle(window);

            Invoke(Named<Button>(view, "Compressed_PasswordCancel"));
            Settle(window);

            Assert.IsFalse(page.PasswordVisible);
            Assert.AreEqual(string.Empty, page.Password);
            Assert.AreEqual(1, Directory.GetFiles(_folder, "*.zip").Length, "nothing was written");
            window.Close();
    });
}
