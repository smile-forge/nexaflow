using Nexaflow.IO.Common;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Pdf;
using Nexaflow.Features.Pdf.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Features.Common.Conversion;
using Nexaflow.Features.Common.Jobs;
using Nexaflow.Features.Conversion;
using NSubstitute;
using SkiaSharp;
using Nexaflow.IO.Native;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.Pdf;

/// <summary>
/// The reader's AI surface. The point of it is that a PDF's content is not in the model's context: the tools
/// are the only way in, so what they refuse, clamp or admit to matters as much as what they return.
/// </summary>
[TestClass]
[CoversNode("pdf-ai")]
public class PdfViewModelAiTests
{
    private static string Sample(string name) => TestSampleData.Path("pdf", name);

    private static async Task<PdfViewModel> LoadedVm(string sample = "outline.pdf")
    {
        var vm = new PdfViewModel(Sample(sample), Substitute.For<IShellServices>(), VirtualFileSystem.Instance, new PdfConfig());
        await vm.LoadAsync();
        return vm;
    }

    private static IClientTool Tool(PdfViewModel vm, string name)
    {
        var tool = vm.GetClientTools().FirstOrDefault(t => t.Name == name);
        Assert.IsNotNull(tool, $"{name} should be offered");
        return tool;
    }

    private static Task<ToolResult> Invoke(PdfViewModel vm, string name, JsonObject? args = null)
        => Tool(vm, name).InvokeAsync(args ?? [], CancellationToken.None);

    // ── The surface ───────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("pdf-ai-act")]
    public void EveryToolIsOffered_AndNoneOfThemWrites() => AsyncPump.Run(async () =>
    {
        var vm = await EditableVm("outline.pdf", EditingShell());
        try
        {
            var names = vm.GetClientTools().Select(t => t.Name).ToArray();

            CollectionAssert.AreEquivalent(
                new[]
                {
                    "pdf_get_info", "pdf_outline", "pdf_read_text", "pdf_find_text", "pdf_read_scans",
                    "pdf_list_images", "pdf_get_image", "pdf_page_image", "pdf_view_page", "pdf_set_margins", "pdf_edit_image", "pdf_split_pages", "pdf_merge_pages",
                                        "pdf_set_zoom", "pdf_show_find", "pdf_undo", "pdf_redo", "pdf_set_page_size", "pdf_save", "pdf_save_as", "pdf_extract_images",
                },
                names);

            // Reading a document the user already opened changes nothing, and an edit is staged — undone as the user's are, written
            // only when they save — so nothing that reads or stages stops to ask permission: a prompt per page would make reading a
            // report unusable. What writes a file — the PDF itself, or its images — is put to the user first.
            string[] writing = ["pdf_save", "pdf_save_as", "pdf_extract_images"];
            Assert.IsTrue(vm.GetClientTools().Where(t => !writing.Contains(t.Name)).All(t => t.Safety == ToolSafety.SafeOperation));
            Assert.IsTrue(vm.GetClientTools().Where(t => writing.Contains(t.Name)).All(t => t.Safety == ToolSafety.RequiresApproval));
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-image-edit")]
    public void EditImage_IsNotOffered_WhereTheAppHasNoImageEditor() => AsyncPump.Run(async () =>
    {
        // An app shipped without the image editor has nowhere to open a page's image: the tool is not offered, nor spoken of.
        var vm = await EditableVm("outline.pdf", RunningShell());
        try
        {
            Assert.IsFalse(vm.GetClientTools().Any(tool => tool.Name == "pdf_edit_image"));
            Assert.IsFalse(vm.GetAiSystemPromptGuidance()!.Contains("pdf_edit_image", StringComparison.Ordinal));
            Assert.IsTrue(vm.GetClientTools().Any(tool => tool.Name == "pdf_set_margins"), "the other edits are offered all the same");
        }
        finally { vm.Dispose(); }
    });

    private static IPageReading Reading(ToolModelsState state)
    {
        var reading = Substitute.For<IPageReading>();
        reading.State.Returns(state);
        reading.ModelsVersion.Returns("test-" + Guid.NewGuid().ToString("N"));
        reading.ReadPageAsync(Arg.Any<string>(), Arg.Any<IProgress<PageBlock>?>(), Arg.Any<CancellationToken>())
               .Returns(Task.FromResult<IReadOnlyList<PageBlock>>([new PageBlock(PageBlockKind.Text, 0, 0, 1, 1, "The peregrine nests on cliffs.")]));
        return reading;
    }

    /// <summary>
    /// The reader over <paramref name="sample"/>, offered what pages convert into — Markdown, read by <paramref name="reading"/> — and
    /// handed their text, as the app's conversion feature does both; the readings and drafts kept in a test folder of their own.
    /// </summary>
    private static PdfViewModel Converting(string sample, IShellServices shell, IPageReading reading)
    {
        var folder = TestTemp.CreateSubdirectory("nexaflow-pdf-conversion-").FullName;
        var readings = new PageReadings(System.IO.Path.Combine(folder, "readings"));
        var ai = Substitute.For<IAIService>();
        var pictures = NativeSystem.ForThisMachine().Pictures;
        var markdown = new PagesToMarkdown(shell, ai, readings, pictures, null, reading, System.IO.Path.Combine(folder, "drafts"));
        // Asked before it is handed to the substitute: reading the page reading's state inside Returns would answer that call instead.
        IReadOnlyList<IContentConversion> offered = markdown.Available ? [markdown] : [];
        var conversions = Substitute.For<IContentConversions>();
        conversions.For(typeof(PagePictures)).Returns(offered);
        return new PdfViewModel(Sample(sample), shell, VirtualFileSystem.Instance, new PdfConfig(), conversions, new PageTexts(readings, ai, pictures, null, reading));
    }

    /// <summary>An offer of models that are not here yet, to be fetched.</summary>
    private static IModelsOffer Missing()
    {
        var offer = Substitute.For<IModelsOffer>();
        offer.CanRun.Returns(true);
        offer.CanDownload.Returns(true);
        offer.MissingBytes.Returns(4L << 30);
        return offer;
    }

    private static IShellServices RunningShell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunUiWorkHere();
        return shell;
    }

    /// <summary>A shell whose app has the image editor, the page a document's images are opened in.</summary>
    private static IShellServices EditingShell()
    {
        var shell = RunningShell();
        shell.CanOpenTab("Artist").Returns(true);
        return shell;
    }

    /// <summary>A copy of <paramref name="sample"/> open as its tab opens it, its images published on a runtime's file system.</summary>
    private static async Task<PdfViewModel> EditableVm(string sample, IShellServices shell)
    {
        var copy = System.IO.Path.Combine(TestTemp.CreateSubdirectory().FullName, sample);
        System.IO.File.Copy(Sample(sample), copy);
        var vm = new PdfViewModel(copy, shell, VirtualFileSystem.Instance, new PdfConfig(),
                                  publisher: new Nexaflow.IO.Common.Locations.LocationFileSystem(VirtualFileSystem.Instance));
        await vm.LoadAsync();
        vm.PagesPanel.CanEdit = true;
        return vm;
    }

    [TestMethod]
    [CoversNode("pdf-page-margins")]
    public void SetMargins_MovesThePagesContent_AsOneEditTheUserCanUndo_AndRefusesWhatCannotBe() => AsyncPump.Run(async () =>
    {
        var vm = await EditableVm("outline.pdf", EditingShell());
        try
        {
            var refused = await Invoke(vm, "pdf_set_margins", new JsonObject { ["unit"] = "cubits" });
            Assert.IsFalse(refused.Success, "a unit margins are not given in is refused");
            var tooWide = await Invoke(vm, "pdf_set_margins", new JsonObject { ["left"] = 400, ["right"] = 400, ["unit"] = "pt" });
            Assert.IsFalse(tooWide.Success, "margins that leave no room are refused");
            Assert.IsFalse(vm.IsDirty);

            var result = await Invoke(vm, "pdf_set_margins", new JsonObject
            {
                ["top"] = 15, ["bottom"] = 15, ["left"] = 25, ["right"] = 25, ["pages"] = new JsonArray(1, 2),
            });

            Assert.IsTrue(result.Success, result.ModelText);
            StringAssert.Contains(result.ModelText, "2 page(s)");
            Assert.IsTrue(vm.IsDirty, "staged on the document, as the user's own edit is");
            vm.UndoCommand.Execute(null);
            Assert.IsFalse(vm.IsDirty, "one edit, undone");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-image-edit")]
    public void EditImage_OpensThePagesImage_InTheImageEditor_FromTheDocumentsPublishedImages() => AsyncPump.Run(async () =>
    {
        var shell = EditingShell();
        var vm = await EditableVm("image-only.pdf", shell);
        try
        {
            var outOfRange = await Invoke(vm, "pdf_edit_image", new JsonObject { ["page"] = 1, ["index"] = 2 });
            Assert.IsFalse(outOfRange.Success, "the page draws one image");
            StringAssert.Contains(outOfRange.ModelText, "1:", "and the answer says which there are");

            var result = await Invoke(vm, "pdf_edit_image", new JsonObject { ["page"] = 1 });

            Assert.IsTrue(result.Success, result.ModelText);
            shell.Received(1).OpenTab("Artist", Arg.Is<Dictionary<string, string>>(given => given["path"].StartsWith("::pdf-", StringComparison.Ordinal)));
            Assert.IsFalse(vm.IsDirty, "opening it changes nothing");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-image-edit")]
    public void EditImage_SaysSo_WhenThePageHasNoImageToEdit() => AsyncPump.Run(async () =>
    {
        var vm = await EditableVm("text.pdf", EditingShell());
        try
        {
            var result = await Invoke(vm, "pdf_edit_image", new JsonObject { ["page"] = 1 });

            Assert.IsTrue(result.Success);
            StringAssert.Contains(result.ModelText, "no image that can be edited");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-split-pages")]
    public void SplitPages_CutsSheetsPrintedDoubleSided_TwoByTwo_IntoReadingOrder_AsOneEdit() => AsyncPump.Run(async () =>
    {
        var vm = await EditableVm("outline.pdf", EditingShell());
        try
        {
            var refused = await Invoke(vm, "pdf_split_pages", new JsonObject { ["parts"] = 3, ["direction"] = "grid" });
            Assert.IsFalse(refused.Success, "three parts make no grid");
            var noPage = await Invoke(vm, "pdf_split_pages", new JsonObject { ["parts"] = 2, ["pages"] = new JsonArray(9) });
            Assert.IsFalse(noPage.Success, "the document has no page 9");
            Assert.IsFalse(vm.IsDirty);

            var result = await Invoke(vm, "pdf_split_pages", new JsonObject
            {
                ["parts"] = 4, ["direction"] = "grid", ["order"] = "double_sided_cut", ["pages"] = new JsonArray(1, 2),
            });

            Assert.IsTrue(result.Success, result.ModelText);
            Assert.AreEqual(9, vm.PageCount, "two sheets cut into eight pages, the third left as it was");
            vm.UndoCommand.Execute(null);
            Assert.AreEqual(3, vm.PageCount, "one edit, undone");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-merge-pages")]
    public void MergePages_FoldsThePagesIntoABooklet_OnPaperAsked_AsOneEdit() => AsyncPump.Run(async () =>
    {
        var vm = await EditableVm("outline.pdf", EditingShell());
        try
        {
            var refused = await Invoke(vm, "pdf_merge_pages", new JsonObject { ["per_sheet"] = 3, ["booklet"] = true });
            Assert.IsFalse(refused.Success, "a booklet is two to a side");
            var unknown = await Invoke(vm, "pdf_merge_pages", new JsonObject { ["per_sheet"] = 2, ["paper"] = "B7" });
            Assert.IsFalse(unknown.Success, "a paper not offered is refused");
            var unfolded = await Invoke(vm, "pdf_merge_pages", new JsonObject { ["per_sheet"] = 2, ["cut"] = "two_copies" });
            Assert.IsFalse(unfolded.Success, "only a booklet's sheets are cut two to a paper");

            var result = await Invoke(vm, "pdf_merge_pages", new JsonObject { ["per_sheet"] = 2, ["booklet"] = true, ["paper"] = "A4" });

            Assert.IsTrue(result.Success, result.ModelText);
            Assert.AreEqual(2, vm.PageCount, "three pages, padded to four, on one sheet's two sides");
            StringAssert.Contains(result.ModelText, "booklet");
            vm.UndoCommand.Execute(null);
            Assert.AreEqual(3, vm.PageCount, "one edit, undone");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-merge-pages")]
    public void MergePages_PrintsABookletHalfThePapersSize_TwoCopiesToAPaper_AndSaysHowToCutIt() => AsyncPump.Run(async () =>
    {
        var vm = await EditableVm("outline.pdf", EditingShell());
        try
        {
            var result = await Invoke(vm, "pdf_merge_pages", new JsonObject
            {
                ["per_sheet"] = 2, ["booklet"] = true, ["paper"] = "pages_own", ["cut"] = "two_copies",
            });

            Assert.IsTrue(result.Success, result.ModelText);
            Assert.AreEqual(2, vm.PageCount, "one booklet sheet's two sides, each printed twice on one paper");
            StringAssert.Contains(result.ModelText, "long edge");
            vm.UndoCommand.Execute(null);
            Assert.AreEqual(3, vm.PageCount, "one edit, undone");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-scans-notice")]
    public void AScannedDocument_OffersItsScansForReading_WherePageReadingRuns() => AsyncPump.Run(async () =>
    {
        var offered = Converting("image-only.pdf", RunningShell(), Reading(ToolModelsState.NotDownloaded));
        var none = new PdfViewModel(Sample("image-only.pdf"), RunningShell(), VirtualFileSystem.Instance, new PdfConfig());
        try
        {
            await offered.LoadAsync();
            await none.LoadAsync();

            Assert.IsTrue(offered.HasScans);
            Assert.IsFalse(string.IsNullOrEmpty(offered.ScansSummary));
            Assert.IsFalse(none.HasScans, "no page reading here: nothing to offer");
        }
        finally
        {
            offered.Dispose();
            none.Dispose();
        }
    });

    /// <summary>
    /// Converting to Markdown before page reading is here offers its download above the document, the scans notice giving way to it;
    /// fetched, the conversion begins as the workspace's job; put away, the notice comes back.
    /// </summary>
    [TestMethod]
    [CoversNode("pdf-scans-notice")]
    public void TheScansNotice_GivesWayToTheDownloadAConversionWaitsOn_AndTheConversionBeginsOnceItHasCome() => AsyncPump.Run(async () =>
    {
        var shell = RunningShell();
        var offer = Missing();
        shell.OfferModels(Arg.Any<IReadOnlyList<IToolModels>>()).Returns(offer);
        var reading = Reading(ToolModelsState.NotDownloaded);
        var vm = Converting("image-only.pdf", shell, reading);
        try
        {
            await vm.LoadAsync();
            Assert.IsTrue(vm.ShowsScansNotice);
            var told = new List<string?>();
            vm.PropertyChanged += (_, e) => told.Add(e.PropertyName);

            vm.OpenConvertCommand.Execute(null);
            Assert.IsTrue(vm.IsConvertOpen, "Convert lists what the document converts into");
            vm.ConvertCommand.Execute(vm.Conversions.Single(c => c.To == "markdown"));

            Assert.IsTrue(vm.ShowsConversionOffer, "the download it waits on is offered above the document");
            StringAssert.Contains(vm.ConversionNotice, "Markdown");
            Assert.IsFalse(vm.ShowsScansNotice, "the scans notice gives way to it");
            CollectionAssert.Contains(told, nameof(PdfViewModel.ShowsScansNotice));
            vm.DownloadForConversionCommand.Execute(null);
            offer.Received(1).Download();

            reading.State.Returns(ToolModelsState.Ready);
            offer.Ready += Raise.Event();
            shell.Received(1).StartWorkspaceJob(Arg.Any<IWorkspaceJob>());
            Assert.IsFalse(vm.ShowsConversionOffer, "once it has come, the conversion is the workspace's");
            Assert.IsTrue(vm.ShowsScansNotice);

            vm.ConvertCommand.Execute(vm.Conversions.Single());
            vm.DismissConversionOfferCommand.Execute(null);
            Assert.IsTrue(vm.ShowsScansNotice, "put away, the notice comes back");
            shell.Received(1).StartWorkspaceJob(Arg.Any<IWorkspaceJob>());
        }
        finally
        {
            vm.Dispose();
        }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-read-scans")]
    public void ReadScans_ReadsThemWithPageReading_AndReadTextThenIncludesTheirText() => AsyncPump.Run(async () =>
    {
        var vm = Converting("image-only.pdf", RunningShell(), Reading(ToolModelsState.Ready));
        try
        {
            await vm.LoadAsync();

            var scans = await Invoke(vm, "pdf_read_scans");
            var text = await Invoke(vm, "pdf_read_text", new JsonObject { ["page_from"] = 1 });
            var found = await Invoke(vm, "pdf_find_text", new JsonObject { ["query"] = "peregrine" });

            Assert.IsFalse(scans.IsError, scans.ModelText);
            StringAssert.Contains(scans.ModelText, "--- page 1 ---");
            StringAssert.Contains(scans.ModelText, "The peregrine nests on cliffs.");
            StringAssert.Contains(text.ModelText, "The peregrine nests on cliffs.");
            StringAssert.Contains(found.ModelText, "p.1:");
        }
        finally { vm.Dispose(); }
    });

    /// <summary>
    /// The conversion is offered to the model only where the document converts into something, hands the whole document to the
    /// workspace as Convert does, is put to the user first, and is refused while what it runs on has to be downloaded.
    /// </summary>
    [TestMethod]
    [CoversNode("pdf-ai-act-convert")]
    public void Convert_HandsTheDocumentToTheWorkspace_AsConvertDoes_AndIsRefusedWhereAModelIsToDownload() => AsyncPump.Run(async () =>
    {
        var plain = await LoadedVm();
        try { Assert.IsFalse(plain.GetClientTools().Any(tool => tool.Name == "pdf_convert"), "nothing to convert into: not offered"); }
        finally { plain.Dispose(); }

        var shell = EditingShell();
        var offer = Missing();
        shell.OfferModels(Arg.Any<IReadOnlyList<IToolModels>>()).Returns(offer);
        IWorkspaceJob? job = null;
        shell.When(s => s.StartWorkspaceJob(Arg.Any<IWorkspaceJob>())).Do(call => job = call.Arg<IWorkspaceJob>());
        var vm = Converting("outline.pdf", shell, Reading(ToolModelsState.Ready));
        try
        {
            await vm.LoadAsync();
            Assert.AreEqual(ToolSafety.RequiresApproval, Tool(vm, "pdf_convert").Safety, "it starts a job that makes a document: put to the user first");

            var refused = await Invoke(vm, "pdf_convert");
            Assert.IsFalse(refused.Success, "what it runs on is to be downloaded, which is the user's to start");
            Assert.IsNull(job);
            Assert.IsFalse(vm.ShowsConversionOffer, "and no offer is put up in the user's tab");

            var unknown = await Invoke(vm, "pdf_convert", new JsonObject { ["to"] = "haiku" });
            Assert.IsFalse(unknown.Success);

            offer.IsReady.Returns(true);
            var done = await Invoke(vm, "pdf_convert", new JsonObject { ["to"] = "markdown" });
            Assert.IsTrue(done.Success, done.ModelText);
            Assert.IsNotNull(job, "handed to the workspace, as Convert hands it");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-convert-markdown")]
    public void ConvertingTheDocument_ReadsEveryPage_DrawnAsTheReaderDrawsIt() => AsyncPump.Run(async () =>
    {
        // A document whose pages carry text of their own: none is a scan, and every one is read, each as a picture the
        // reader drew at the resolution page reading reads at.
        var reading = Reading(ToolModelsState.Ready);
        var pictures = new List<(int Width, int Height)>();
        reading.ReadPageAsync(Arg.Any<string>(), Arg.Any<IProgress<PageBlock>?>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            using var codec = SKCodec.Create(call.Arg<string>()) ?? throw new InvalidDataException("not a picture");
            pictures.Add((codec.Info.Width, codec.Info.Height));
            return Task.FromResult<IReadOnlyList<PageBlock>>([new PageBlock(PageBlockKind.Text, 0, 0, 1, 1, "A page of its own.")]);
        });
        var shell = RunningShell();
        var ready = Substitute.For<IModelsOffer>();
        ready.IsReady.Returns(true);
        shell.OfferModels(Arg.Any<IReadOnlyList<IToolModels>>()).Returns(ready);
        IWorkspaceJob? job = null;
        shell.When(s => s.StartWorkspaceJob(Arg.Any<IWorkspaceJob>())).Do(call => job = call.Arg<IWorkspaceJob>());
        var vm = Converting("outline.pdf", shell, reading);
        try
        {
            await vm.LoadAsync();
            Assert.IsTrue(vm.PageCount > 1, "a document of several pages");
            var size = vm.PageSizeAt(0)!.Value;

            vm.ConvertCommand.Execute(vm.Conversions.Single());
            Assert.IsNotNull(job, "what it runs on is here: the conversion is handed to the workspace at once");
            vm.Dispose();
            await job!.RunAsync(Substitute.For<IJobRun>(), CancellationToken.None);

            Assert.AreEqual(vm.PageCount, pictures.Count, "every page read, though none is a scan — the tab closed first");
            Assert.AreEqual(Math.Round(size.Width * 200 / 72), pictures[0].Width, 1, "drawn at 200 dots an inch");
            shell.Received(1).OpenTab("Writing", Arg.Any<Dictionary<string, string>?>());
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-scan-reading")]
    public void AScannedDocument_SaysSoAboveIt_UntilTheReaderPutsTheNoticeAway() => AsyncPump.Run(async () =>
    {
        var vm = Converting("image-only.pdf", RunningShell(), Reading(ToolModelsState.Ready));
        try
        {
            await vm.LoadAsync();

            Assert.IsTrue(vm.ShowsScansNotice, "a document of scans says so above it");
            StringAssert.Contains(vm.ScansSummary, "1");
            vm.DismissScansNoticeCommand.Execute(null);
            Assert.IsFalse(vm.ShowsScansNotice);
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-scan-reading")]
    public void ADocumentWithText_HasNoScansNotice() => AsyncPump.Run(async () =>
    {
        var vm = Converting("outline.pdf", RunningShell(), Reading(ToolModelsState.Ready));
        try
        {
            await vm.LoadAsync();
            Assert.IsFalse(vm.ShowsScansNotice);
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-read-scans")]
    public void ReadScans_OnADocumentWithNone_SaysSo() => AsyncPump.Run(async () =>
    {
        var vm = Converting("outline.pdf", RunningShell(), Reading(ToolModelsState.Ready));
        try
        {
            await vm.LoadAsync();

            var result = await Invoke(vm, "pdf_read_scans");

            Assert.IsFalse(result.IsError);
            StringAssert.Contains(result.Summary, "no scanned pages");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-context")]
    public void Context_NamesTheDocumentAndSaysTheTextIsNotInIt() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm();
        try
        {
            var ctx = vm.GetContext();

            StringAssert.Contains(ctx, "outline.pdf");
            StringAssert.Contains(ctx, "3");                    // page count
            StringAssert.Contains(ctx, "table of contents");
            StringAssert.Contains(ctx, "pdf_");                  // points at the tools
            Assert.IsTrue(vm.IsContextReady);
            Assert.IsFalse(ctx.Contains("first page"),
                "the document's body must NOT be dumped into context — that's what pdf_read_text is for");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    public void SecurityContext_IsPerDocument() => AsyncPump.Run(async () =>
    {
        var a = await LoadedVm("outline.pdf");
        var b = await LoadedVm("text.pdf");
        try
        {
            // Two PDF tabs pinned into one conversation have to stay distinguishable rather than collapsing
            // onto whichever was pinned first.
            StringAssert.Contains(a.GetSecurityContext(), "outline.pdf");
            Assert.AreNotEqual(a.GetSecurityContext(), b.GetSecurityContext());
            Assert.AreEqual(ContextSecurityRisk.Low, a.GetContextSecurityRisk());
        }
        finally { a.Dispose(); b.Dispose(); }
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("pdf-ai-act-read-text")]
    public void ReadText_MarksEachPage() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm();
        try
        {
            var result = await Invoke(vm, "pdf_read_text", new JsonObject { ["page_from"] = 1, ["page_to"] = 3 });

            Assert.IsTrue(result.Success);
            StringAssert.Contains(result.ModelText, "--- page 1 ---");
            StringAssert.Contains(result.ModelText, "--- page 3 ---");
            StringAssert.Contains(result.ModelText, "second page");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-read-text")]
    public void ReadText_ErrorsOnAPageThatDoesNotExist() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm();
        try
        {
            // Silently reading page 1 when the model asked for page 500 would have it draw confident
            // conclusions about the wrong part of the document.
            var result = await Invoke(vm, "pdf_read_text", new JsonObject { ["page_from"] = 500 });

            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.IsError);
            StringAssert.Contains(result.ModelText, "3");   // says how many pages there actually are
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-read-text")]
    public void ReadText_SaysAPageIsProbablyAScan_RatherThanReturningNothing() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm("image-only.pdf");
        try
        {
            var result = await Invoke(vm, "pdf_read_text", new JsonObject { ["page_from"] = 1 });

            Assert.IsTrue(result.Success, "no text is a real answer, not a failure");
            StringAssert.Contains(result.ModelText, "pdf_page_image");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-find-text")]
    public void FindText_ReportsThePageAPhraseIsOn() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm();
        try
        {
            var result = await Invoke(vm, "pdf_find_text", new JsonObject { ["query"] = "third" });

            Assert.IsTrue(result.Success);
            StringAssert.Contains(result.ModelText, "p.3");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-find-text")]
    public void FindText_SaysWhereToLookNext_WhenThereIsNoTextToSearch() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm("image-only.pdf");
        try
        {
            var result = await Invoke(vm, "pdf_find_text", new JsonObject { ["query"] = "anything" });

            Assert.IsTrue(result.Success);
            StringAssert.Contains(result.ModelText, "pdf_page_image");
        }
        finally { vm.Dispose(); }
    });

    // ── Outline and info ──────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("pdf-ai-act-outline")]
    public void Outline_ListsEntriesWithTheirPages() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm();
        try
        {
            var result = await Invoke(vm, "pdf_outline");

            Assert.IsTrue(result.Success);
            StringAssert.Contains(result.ModelText, PdfSamples.OutlineRootTitle);
            StringAssert.Contains(result.ModelText, PdfSamples.OutlineChildTitle);
            StringAssert.Contains(result.ModelText, "p.3");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-outline")]
    public void Outline_SaysSoWhenThereIsNone() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm("text.pdf");
        try
        {
            var result = await Invoke(vm, "pdf_outline");

            Assert.IsTrue(result.Success, "no table of contents is the common case, not an error");
            StringAssert.Contains(result.ModelText, "no table of contents");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-get-info")]
    public void GetInfo_ReportsTheDocumentsOwnDescription() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm("text.pdf");
        try
        {
            var result = await Invoke(vm, "pdf_get_info");

            Assert.IsTrue(result.Success);
            StringAssert.Contains(result.ModelText, PdfSamples.MetadataTitle);
            StringAssert.Contains(result.ModelText, "1 page");
        }
        finally { vm.Dispose(); }
    });

    // ── Images ────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("pdf-ai-act-page-image")]
    public void PageImage_ReadsAScannedPage_WithNoRendererWiredAtAll() => AsyncPump.Run(async () =>
    {
        // The branch that makes a scanned PDF readable without a browser: a scanned page IS one full-page
        // image, so it comes straight out of the file at source resolution. No view is attached here, which
        // is exactly the point — this must not depend on one.
        var vm = await LoadedVm("image-only.pdf");
        try
        {
            var result = await Invoke(vm, "pdf_page_image", new JsonObject { ["page"] = 1 });

            Assert.IsTrue(result.Success);
            Assert.IsNotNull(result.Images);
            Assert.AreEqual(1, result.Images.Count);
            Assert.IsTrue(result.Images[0].Bytes.Length > 0);

            // The text has to stand alone too: when a separate vision model is configured the shell replaces
            // the bytes with its description, and when none can see images they're dropped entirely.
            StringAssert.Contains(result.ModelText, "Page 1");
            StringAssert.Contains(result.ModelText, "scan");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-page-image")]
    public void PageImage_DrawsATextPage_AsTheReaderShowsIt() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm("text.pdf");
        try
        {
            var result = await Invoke(vm, "pdf_page_image", new JsonObject { ["page"] = 1 });

            Assert.IsTrue(result.Success, "a page with text and no picture is drawn, as the reader draws it");
            Assert.IsNotNull(result.Images);
            Assert.AreEqual(1, result.Images.Count);
            Assert.AreEqual("image/png", result.Images[0].MimeType);
            Assert.IsTrue(result.Images[0].Bytes.Length > 0);
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-page-image")]
    public void PageImage_SaysWhatToTryInstead_ForAPageTheDocumentLacks() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm("text.pdf");
        try
        {
            var result = await Invoke(vm, "pdf_page_image", new JsonObject { ["page"] = 99 });

            Assert.IsFalse(result.Success, "a page past the end can't be pictured");
            StringAssert.Contains(result.ModelText, "pdf_read_text");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-get-image")]
    public void GetImage_ReturnsTheEmbeddedImage() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm("image-only.pdf");
        try
        {
            var result = await Invoke(vm, "pdf_get_image", new JsonObject { ["page"] = 1 });

            Assert.IsTrue(result.Success);
            Assert.IsNotNull(result.Images);
            Assert.AreEqual("image/png", result.Images[0].MimeType);
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-get-image")]
    public void GetImage_ErrorsOnAPageWithNoImages() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm("text.pdf");
        try
        {
            var result = await Invoke(vm, "pdf_get_image", new JsonObject { ["page"] = 1 });

            Assert.IsFalse(result.Success);
            StringAssert.Contains(result.ModelText, "pdf_page_image");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-list-images")]
    public void ListImages_ReportsRepeatsWithoutReturningAnyBytes() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm("repeated-image.pdf");
        try
        {
            var result = await Invoke(vm, "pdf_list_images");

            Assert.IsTrue(result.Success);
            Assert.IsNull(result.Images, "the inventory is how the model decides what's worth fetching");
            StringAssert.Contains(result.ModelText, "distinct");
        }
        finally { vm.Dispose(); }
    });

    // ── Driving the view ──────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("pdf-ai-act-view-page")]
    public void ViewPage_FailsHonestly_WithNoViewAttached() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm();
        try
        {
            var result = await Invoke(vm, "pdf_view_page", new JsonObject { ["page"] = 2 });

            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.IsError, "claiming to have moved a view that isn't there would be a lie");
        }
        finally { vm.Dispose(); }
    });

    [TestMethod]
    [CoversNode("pdf-ai-act-view-page")]
    [CoversNode("pdf-page-navigation")]
    public void ViewPage_MovesTheReader_AndRefusesAPageTheDocumentLacks() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm();
        try
        {
            int? shown = null;
            vm.NavigateToPage = (page, _) =>
            {
                shown = page;
                return true;
            };

            var moved = await Invoke(vm, "pdf_view_page", new JsonObject { ["page"] = 2 });
            Assert.IsTrue(moved.Success);
            Assert.AreEqual(2, shown);

            shown = null;
            var past = await Invoke(vm, "pdf_view_page", new JsonObject { ["page"] = vm.PageCount + 1 });
            Assert.IsFalse(past.Success);
            Assert.IsNull(shown, "a page that isn't there is not scrolled to");
            StringAssert.Contains(past.ModelText, vm.PageCount.ToString());
        }
        finally { vm.Dispose(); }
    });

    // ── Unreadable documents ──────────────────────────────────────────────────

    [TestMethod]
    public void UnreadableDocument_IsAdmitted_NotReportedAsEmpty() => AsyncPump.Run(async () =>
    {
        var vm = await LoadedVm("corrupt.pdf");
        try
        {
            Assert.IsTrue(vm.IsContextReady, "a document that will never parse must not block the send forever");

            var result = await Invoke(vm, "pdf_read_text");

            Assert.IsFalse(result.Success);
            Assert.IsTrue(result.IsError,
                "'couldn't read it' and 'it says nothing' must not collapse into each other");
        }
        finally { vm.Dispose(); }
    });
}
