using Nexaflow.IO.Common;
using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using System.IO;
using System.Linq;
using Nexaflow.Markdown.Ast;
using Nexaflow.Features.Writing.Markdown;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Editing;

namespace Nexaflow.Tests.Features.Markdown;

/// <summary>
/// Headless command / view-state tests for <see cref="WritingViewModel"/> — the pure-state
/// behaviour behind the toolbar's source/preview toggle and Save button, plus the AI-context
/// surface. Load, dirty-tracking and save round-tripping are covered in
/// <see cref="MarkdownViewModelEditingTests"/>; this file adds the toggle round-trip, the
/// Save-when-clean no-op, and the context string/object reflecting dirty + file state.
///
/// The view-model takes an <c>IShellServices</c>, to marshal AI-tool edits to the UI thread and to
/// route a link out of the document; a bare substitute suffices for everything else here.
///
/// Coverage is declared per method: each toolbar control is its own product-tree leaf, so the test that
/// drives that control's command/state names it rather than the panel that hosts them.
/// </summary>
[TestClass]
public class MarkdownViewModelTests
{
    private readonly List<string> _tempFiles = [];

    [TestCleanup]
    public void Cleanup()
    {
        foreach (var path in _tempFiles)
            try { File.Delete(path); } catch { }
    }

    private async Task<WritingViewModel> MakeAsync(string content = "# Title\n\nBody.\n") => (await MakeWithShellAsync(content)).Vm;

    /// <summary>The same document, with the shell it talks to in hand — for what the view-model asks of the host.</summary>
    private async Task<(WritingViewModel Vm, IShellServices Shell)> MakeWithShellAsync(string content = "# Title\n\nBody.\n", IWritingFormat? format = null)
    {
        var path = TestTemp.CreateFile();
        File.WriteAllText(path, content);
        _tempFiles.Add(path);

        var shell = Substitute.For<IShellServices>();
        var vm = new WritingViewModel(format ?? new MarkdownWritingFormat(), path, shell, VirtualFileSystem.Instance);
        await vm.Loaded;
        return (vm, shell);
    }

    // ── File name label ───────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("markdown-filename")]
    public async Task FileName_IsTheOpenDocumentsName_NotItsPath()
    {
        var vm = await MakeAsync();

        Assert.AreEqual(Path.GetFileName(vm.FilePath), vm.FileName);
        Assert.IsFalse(vm.FileName.Contains(Path.DirectorySeparatorChar),
                       "The toolbar label shows the file name only.");
    }

    // ── Outline ───────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("writing-outline")]
    public async Task TheOutline_IsCollapsedUntilAskedFor_AndShownOnlyBesideTheRenderedDocument()
    {
        var vm = await MakeAsync();

        Assert.IsFalse(vm.IsOutlineOpen, "collapsed until the reader asks for it");
        Assert.IsFalse(vm.ShowOutline);

        vm.ToggleOutlineCommand.Execute(null);
        Assert.IsTrue(vm.ShowOutline);

        vm.ViewMode = WritingViewMode.Source;
        Assert.IsFalse(vm.ShowOutline, "the raw source alone is not laid out, so it has no outline to list");
        Assert.IsFalse(vm.ToggleOutlineCommand.CanExecute(null));

        vm.ViewMode = WritingViewMode.Split;
        Assert.IsTrue(vm.ShowOutline, "still open, beside the rendered half");
    }

    [TestMethod]
    [CoversNode("writing-outline")]
    public async Task TheOutline_IndentsEachHeadingByHowFarBelowTheHighestItRanks()
    {
        var vm = await MakeAsync();

        vm.TakeOutline([new OutlineHeading("Intro", 2, "intro"), new OutlineHeading("Detail", 3, "detail"), new OutlineHeading("Deep", 5, "deep")]);

        CollectionAssert.AreEqual(new[] { 0.0, 14.0, 42.0 }, vm.Outline.Select(item => item.IndentWidth).ToArray());
        CollectionAssert.AreEqual(new[] { "Intro", "Detail", "Deep" }, vm.Outline.Select(item => item.Title).ToArray());
        Assert.IsTrue(vm.HasOutline);

        vm.TakeOutline([]);
        Assert.IsFalse(vm.HasOutline, "a document with no heading says so instead");
    }

    [TestMethod]
    [CoversNode("markdown-links")]
    public async Task FollowLink_IsTheShellsToRoute_AndSaysWhetherAnythingTookIt()
    {
        var (vm, shell) = await MakeWithShellAsync();

        shell.HandleObject("https://example.com/x").Returns(true);
        Assert.IsTrue(vm.FollowLink("https://example.com/x"), "a feature claimed it, so the document's link handling ends there");

        shell.HandleObject("https://example.com/y").Returns(false);
        Assert.IsFalse(vm.FollowLink("https://example.com/y"), "nothing claimed it, so it is left to open the way links do");

        Assert.IsFalse(vm.FollowLink("   "), "and a link to nowhere is never offered to anybody");
        shell.DidNotReceive().HandleObject("   ");
    }

    // ── A rendered block's picture ────────────────────────────────────────────

    [TestMethod]
    [CoversNode("markdown-block-picture")]
    public async Task SavePicture_WritesThePngWhereTheReaderPicks_NamedForTheDocumentAndTheBlock()
    {
        var path = TestTemp.CreateFile();
        _tempFiles.Add(path);
        File.WriteAllText(path, "# Pets\n");

        var shell = Substitute.For<IShellServices>();
        var chosen = Path.Combine(TestTemp.Root, Guid.NewGuid().ToString("N"));
        _tempFiles.Add(chosen + ".png");
        shell.PickSaveFileAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<string?>(), Arg.Any<long>())
             .Returns(chosen);

        var vm = new WritingViewModel(new MarkdownWritingFormat(), path, shell, VirtualFileSystem.Instance);
        await vm.Loaded;
        byte[] png = [0x89, 0x50, 0x4E, 0x47];

        Assert.IsTrue(await vm.SavePictureAsync(png, "mermaid"));

        // The size goes with the ask, so the dialog can say what the write costs and whether the volume has room.
        await shell.Received(1).PickSaveFileAsync($"{Path.GetFileNameWithoutExtension(path)}-mermaid.png",
                                                  Arg.Is<IReadOnlyList<string>?>(extensions => extensions!.SequenceEqual(new[] { ".png" })),
                                                  Path.GetDirectoryName(path),
                                                  png.Length);
        CollectionAssert.AreEqual(png, File.ReadAllBytes(chosen + ".png"), "written as a .png, whatever the name picked ended with");
    }

    [TestMethod]
    [CoversNode("markdown-block-picture")]
    public async Task SavePicture_WritesNothingWhenThePickIsCancelled()
    {
        var shell = Substitute.For<IShellServices>();
        shell.PickSaveFileAsync(Arg.Any<string>(), Arg.Any<IReadOnlyList<string>?>(), Arg.Any<string?>(), Arg.Any<long>())
             .Returns((string?)null);

        var path = TestTemp.CreateFile();
        _tempFiles.Add(path);

        Assert.IsFalse(await new WritingViewModel(new MarkdownWritingFormat(), path, shell, VirtualFileSystem.Instance).SavePictureAsync([1, 2, 3], null));
    }

    // ── Source / preview toggle (pure state) ──────────────────────────────────

    [TestMethod]
    [CoversNode("markdown-view-mode")]
    public async Task ViewMode_WalksTheSlidersThreeStops()
    {
        var vm = await MakeAsync();

        Assert.AreEqual(WritingViewMode.Rendered, vm.ViewMode);   // default: rendered + inline editing
        Assert.IsTrue(vm.ShowRendered);
        Assert.IsFalse(vm.ShowSource);

        vm.ViewMode = WritingViewMode.Split;
        Assert.IsTrue(vm.IsSplit);
        Assert.IsTrue(vm.ShowRendered, "the split keeps the rendered half");
        Assert.IsTrue(vm.ShowSource,   "and puts the source beside it");

        vm.ViewMode = WritingViewMode.Source;
        Assert.IsTrue(vm.ShowSource);
        Assert.IsFalse(vm.ShowRendered);
        Assert.IsFalse(vm.IsSplit);
    }

    /// <summary>The slider binds a number, not the enum, so the number has to be the honest inverse of it.</summary>
    [TestMethod]
    [CoversNode("markdown-view-mode")]
    public async Task ViewModeIndex_IsTheSlidersPosition_AndReadsAsTheNearestStop()
    {
        var vm = await MakeAsync();

        Assert.AreEqual(0d, vm.ViewModeIndex);

        vm.ViewModeIndex = 1;
        Assert.AreEqual(WritingViewMode.Split, vm.ViewMode);

        // Mid-drag the slider hands over a value between two stops; it reads as the one it is nearest,
        // and the number reads back as that stop rather than where the thumb happened to be.
        vm.ViewModeIndex = 1.6;
        Assert.AreEqual(WritingViewMode.Source, vm.ViewMode);
        Assert.AreEqual(2d, vm.ViewModeIndex);

        // Off either end it is clamped, rather than cast to a mode that does not exist.
        vm.ViewModeIndex = -3;
        Assert.AreEqual(WritingViewMode.Rendered, vm.ViewMode);
        vm.ViewModeIndex = 9;
        Assert.AreEqual(WritingViewMode.Source, vm.ViewMode);
    }

    [TestMethod]
    [CoversNode("markdown-view-mode")]
    [CoversNode("markdown-source-box")]
    public async Task ChangingTheViewMode_PreservesMarkdownText()
    {
        var vm = await MakeAsync("# Heading\n\nA paragraph.\n");
        var before = vm.Source;

        vm.ViewMode = WritingViewMode.Source;
        Assert.AreEqual(before, vm.Source);     // same backing text across both surfaces
        vm.ViewMode = WritingViewMode.Split;
        Assert.AreEqual(before, vm.Source);
        vm.ViewMode = WritingViewMode.Rendered;
        Assert.AreEqual(before, vm.Source);
    }

    // ── Save command (pure state) ─────────────────────────────────────────────

    [TestMethod]
    [CoversNode("markdown-save")]
    public async Task SaveCommand_CannotExecute_WhenClean()
    {
        var vm = await MakeAsync();

        Assert.IsFalse(vm.SaveCommand.CanExecute(null));
    }

    [TestMethod]
    [CoversNode("markdown-save")]
    public async Task SaveCommand_ExecuteWhenClean_IsNoOp_AndStaysClean()
    {
        var vm = await MakeAsync("# Clean\n");

        await vm.SaveCommand.ExecuteAsync(null);             // disabled-but-invoked: must not throw or dirty

        Assert.IsFalse(vm.IsDirty);
        Assert.IsFalse(vm.SaveCommand.CanExecute(null));
    }

    [TestMethod]
    [CoversNode("markdown-save")]
    public async Task EditThenSave_FlipsCanExecute_ThenBackToFalse()
    {
        var vm = await MakeAsync("# Original\n");
        Assert.IsFalse(vm.SaveCommand.CanExecute(null));

        vm.Document.WriteWhole("# Edited\n");
        Assert.IsTrue(vm.SaveCommand.CanExecute(null));

        await vm.SaveCommand.ExecuteAsync(null);
        Assert.IsFalse(vm.SaveCommand.CanExecute(null));
    }

    // ── AI-context surface ────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("writing-ai-context")]
    public async Task GetContext_Clean_OmitsUnsavedMarker_AndNamesFile()
    {
        var vm = await MakeAsync();

        var context = vm.GetContext();

        StringAssert.Contains(context, vm.FileName);
        Assert.IsFalse(context.Contains("unsaved"), "Clean document should not advertise unsaved changes.");
    }

    [TestMethod]
    [CoversNode("writing-ai-context")]
    public async Task GetContext_Dirty_AdvertisesUnsavedChanges()
    {
        var vm = await MakeAsync();

        vm.Document.WriteWhole("# Dirty now\n");
        var context = vm.GetContext();

        StringAssert.Contains(context, "unsaved");
    }

    [TestMethod]
    [CoversNode("writing-ai-context")]
    public async Task GetContextObject_SelectsTheFile_UnderItsFolder()
    {
        var vm = await MakeAsync();

        var ctx = vm.GetContextObject();

        Assert.IsNotNull(ctx);
        var fileCtx = (Nexaflow.Features.Common.FileSystemContext)ctx!;
        Assert.AreEqual(Path.GetDirectoryName(vm.FilePath), fileCtx.RootPath);
        CollectionAssert.Contains(fileCtx.SelectedItems.ToList(), vm.FilePath);
    }

    // ── Zoom ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// The viewer's own zoom is the shared <c>TextZoom</c>, so its stepping and clamping are pinned once in
    /// <c>TextZoomTests</c>. What is markdown's alone — and what a shared model cannot prove — is that the
    /// tab actually carries one and hands out a usable body size.
    /// </summary>
    [TestMethod]
    [CoversNode("markdown-zoom")]
    public async Task Zoom_ScalesTheDocumentBodySize()
    {
        var vm = await MakeAsync();
        Assert.AreEqual(100, vm.Zoom.Percent, "a freshly opened document is unzoomed");

        var unzoomed = vm.Zoom.FontSize;
        vm.Zoom.Percent = 150;
        Assert.AreEqual(unzoomed * 1.5, vm.Zoom.FontSize, 1e-9,
            "the rendered surface and the source box both bind this");
    }

    /// <summary>
    /// The footer is the format's: what its tally says once the document is read, and again as it is written — the page itself counts nothing.
    /// </summary>
    [TestMethod]
    [CoversNode("markdown-doc-stats")]
    public async Task TheFooter_SaysWhatTheFormatCounts_AsTheDocumentChanges()
    {
        var (vm, _) = await MakeWithShellAsync("# Title\n\nBody text here.\n", new CountedMarkdown());

        Assert.AreEqual("5 words · 3 lines", string.Join(" · ", vm.StatusItems.Select(item => item.Text)),
            "the trailing newline ends the third line rather than starting a fourth");

        vm.Document.WriteWhole("one  two\tthree\nfour");
        Assert.AreEqual("4 words · 2 lines", string.Join(" · ", vm.StatusItems.Select(item => item.Text)),
            "runs of mixed whitespace separate one word, not several");
    }

    /// <summary>Markdown, its footer said plainly — words and lines as numbers, in no language's words — so a test can read it.</summary>
    private sealed class CountedMarkdown : IWritingFormat
    {
        private readonly MarkdownWritingFormat _markdown = new();
        public string Id => _markdown.Id;
        public string DisplayName => _markdown.DisplayName;
        public IReadOnlyList<string> Extensions => _markdown.Extensions;
        public IReadOnlyList<WritingFileType> SaveTypesFor(string path) => _markdown.SaveTypesFor(path);
        public string? WrittenIn(string path) => _markdown.WrittenIn(path);
        public System.Text.Encoding? Encoding => _markdown.Encoding;
        public IWritingPackage? Package => _markdown.Package;
        public IWritingAttachments? Attachments => _markdown.Attachments;
        public WritingViews Views => _markdown.Views;
        public bool HasOutline => _markdown.HasOutline;
        public WritingUnit Unit => _markdown.Unit;
        public bool WritesAsTyped => _markdown.WritesAsTyped;
        public WritingLineEnds LineEnds => _markdown.LineEnds;
        public IWritingTally Tally() => new Plainly();

        private sealed class Plainly : IWritingTally
        {
            private readonly DocumentCounts _counts = new();
            public void Count(ContentDocument document) => _counts.Count(document.ToString());
            public void Carry(ContentSourceChange change) => _counts.Carry(change);
            public IReadOnlyList<WritingStatusItem> Status(long bytes) => [new($"{_counts.Words} words"), new($"{_counts.Lines} lines")];
        }
    }

    [TestMethod]
    [CoversNode("writing-outline")]
    public async Task TheOutline_MarksTheSectionTheReaderIsIn_PassingAHeadingThatNoLongerAnswers()
    {
        var vm = await MakeAsync();
        OutlineHeading intro = new("Intro", 1, "intro"), gone = new("Gone", 2, "gone"), detail = new("Detail", 2, "detail"), end = new("End", 1, "end");
        vm.TakeOutline([intro, gone, detail, end]);

        var starts = new Dictionary<OutlineHeading, int> { [intro] = 10, [detail] = 50, [end] = 90 };
        int? StartOf(OutlineHeading heading) => starts.TryGetValue(heading, out var start) ? start : null;

        vm.Reading(0, StartOf);
        Assert.IsNull(vm.OutlineAt, "above the first heading the reader is in no section");

        vm.Reading(10, StartOf);
        Assert.AreEqual("Intro", vm.OutlineAt?.Title, "standing at a heading is reading its section");

        vm.Reading(60, StartOf);
        Assert.AreEqual("Detail", vm.OutlineAt?.Title, "a heading gone from the document is passed over");

        vm.Reading(500, StartOf);
        Assert.AreEqual("End", vm.OutlineAt?.Title);

        vm.Reading(-1, StartOf);
        Assert.AreEqual("End", vm.OutlineAt?.Title, "a page not laid out moves nothing");

        vm.TakeOutline([intro]);
        Assert.IsNull(vm.OutlineAt, "listed again, nothing is marked until the reader is placed again");
    }
}
