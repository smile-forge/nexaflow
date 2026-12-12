using Nexaflow.IO.Common;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Font.Models;
using Nexaflow.Features.Font.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Localization;
using Nexaflow.Interaction;
using System.IO;

namespace Nexaflow.Tests.Features.Font;

/// <summary>
/// Per-control state and commands behind the Font tab, driven through the view-models rather than the UI. The integrated
/// interaction is covered once by <c>FontViewerJourneyTests</c>, and the view itself by <c>FontViewTests</c> in Tests.Shell; these
/// are the per-leaf assertions for the top bar, the compare list, the details panel and the glyph map.
/// <para>
/// Fonts here come from the <b>installed</b> set rather than the generated .ttf fixture where a real family's faces matter: an
/// installed family has several faces and a full character map, which the one-face fixture does not.
/// </para>
/// </summary>
[TestClass]
public class FontViewModelTests
{
    private static readonly InstalledFonts Installed = new();

    /// <summary>An installed family that is certain to exist on Windows and has several faces.</summary>
    private const string Family = "Segoe UI";

    private static FontViewModel Vm(out IShellServices shell)
    {
        shell = Substitute.For<IShellServices>();
        return new FontViewModel(null, shell, VirtualFileSystem.Instance, Installed);
    }

    private static async Task<FontItemViewModel> ItemAsync(FontPreviewOptions? options = null)
    {
        var item = new FontItemViewModel(LoadedFont.Installed(Family, Installed));
        item.AttachOptions(options ?? new FontPreviewOptions());
        await item.LoadFacesAsync();
        return item;
    }

    // ── Preview Text (font-text-display) ──────────────────────────────────

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-text-display")]
    public async Task PreviewText_HasAPangramByDefault_AndIsSharedByEveryRow()
    {
        var vm = Vm(out _);

        StringAssert.Contains(vm.Options.PreviewText, "quick brown fox");

        // One options object is attached to every item, so editing the box restyles all rows at once.
        var a = await ItemAsync(vm.Options);
        var b = await ItemAsync(vm.Options);
        vm.Options.PreviewText = "Hamburgefonstiv";

        Assert.AreEqual("Hamburgefonstiv", a.Options!.PreviewText);
        Assert.AreEqual("Hamburgefonstiv", b.Options!.PreviewText);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-compare")]
    public void SpecimenLine_CoversLettersDigitsAndSymbols()
    {
        var specimen = new FontPreviewOptions().SpecimenText;

        StringAssert.Contains(specimen, "ABCDEFGHIJKLMNOPQRSTUVWXYZ");
        StringAssert.Contains(specimen, "abcdefghijklmnopqrstuvwxyz");
        StringAssert.Contains(specimen, "0123456789");
    }

    // ── Size Slider (size-slider) ─────────────────────────────────────────

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("size-slider")]
    public void SizeSlider_ConvertsPointsToDips_AndRepublishesOnChange()
    {
        var options = new FontPreviewOptions();
        var raised = new List<string?>();
        options.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        Assert.AreEqual(16, options.PreviewSizePt, "the default preview size");
        Assert.AreEqual(16 * 4.0 / 3.0, options.PreviewSizeDip, 0.001, "text is sized in DIPs (pt x 4/3)");

        options.PreviewSizePt = 72;
        Assert.AreEqual(96, options.PreviewSizeDip, 0.001);
        CollectionAssert.Contains(raised, nameof(FontPreviewOptions.PreviewSizeDip),
            "the previews bind to the DIP value, so it must re-notify when the points change");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("size-slider")]
    public void SpecimenSize_IsFixed_AndDoesNotFollowThePreviewSlider()
    {
        var options = new FontPreviewOptions { PreviewSizePt = 120 };

        // The small alphabet line stays legible at a constant size whatever the preview is set to.
        Assert.AreEqual(9 * 4.0 / 3.0, options.SpecimenSizeDip, 0.001);
    }

    // ── Add / Remove font (add-font, remove-font) ─────────────────────────

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("add-font")]
    public void AddFont_OpensTheFontPickerOverlay()
    {
        var vm = Vm(out var shell);

        vm.AddFontCommand.Execute(null);

        shell.Received(1).ShowOverlay(Arg.Any<FontPickerViewModel>());
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-picker")]
    public async Task Picker_ListsTheInstalledFamilies_NarrowsAsANameIsTyped_AndAddsThePickedOne()
    {
        var vm = Vm(out var shell);
        FontPickerViewModel? picker = null;
        shell.When(s => s.ShowOverlay(Arg.Any<object>())).Do(call => picker = call.Arg<object>() as FontPickerViewModel);

        vm.AddFontCommand.Execute(null);
        Assert.IsNotNull(picker);
        await picker.Loaded;

        Assert.IsFalse(picker.IsLoading);
        Assert.IsTrue(picker.Fonts.Count > 10, "every installed family is offered");
        Assert.IsTrue(picker.Fonts.Any(f => f.DisplayName == Family));

        picker.SearchText = "segoe u";
        Assert.IsTrue(picker.Fonts.Count > 0 && picker.Fonts.All(f => f.DisplayName.Contains("Segoe U", StringComparison.OrdinalIgnoreCase)),
            "typing narrows the list to the families whose name holds it");

        picker.SearchText = Family;
        picker.PickFirstCommand.Execute(null);   // Enter in the search box
        Assert.AreEqual(Family, vm.SelectedFont?.DisplayName, "the first match joins the comparison, selected");
        Assert.IsTrue(vm.SelectedFont!.IsInstalled);
        shell.Received(1).CloseOverlay();
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("remove-font")]
    public async Task RemoveFont_DropsTheRow_AndReselectsSoTheDetailsPanelIsNeverOrphaned()
    {
        var vm = Vm(out _);
        var first = await ItemAsync(vm.Options);
        var second = await ItemAsync(vm.Options);
        vm.Fonts.Add(first);
        vm.Fonts.Add(second);
        vm.SelectedFont = first;

        vm.RemoveFontCommand.Execute(first);

        CollectionAssert.DoesNotContain(vm.Fonts, first);
        Assert.AreSame(second, vm.SelectedFont, "removing the selected font selects a neighbour, not nothing");
        Assert.IsTrue(vm.HasFonts);
        Assert.IsTrue(first.Font.Lifetime.IsCancellationRequested, "a font removed from the list is let go");

        vm.RemoveFontCommand.Execute(second);
        Assert.IsFalse(vm.HasFonts, "the empty-state hint returns once the last font goes");
        Assert.IsNull(vm.SelectedFont);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("remove-font")]
    public async Task RemoveFont_WithNothingPassed_IsASafeNoOp()
    {
        var vm = Vm(out _);
        vm.Fonts.Add(await ItemAsync(vm.Options));

        vm.RemoveFontCommand.Execute(null);

        Assert.AreEqual(1, vm.Fonts.Count);
    }

    // ── Drop (drop-font) ──────────────────────────────────────────────────

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("drop-font")]
    public async Task DroppedFontFiles_JoinTheComparison_AndOtherFilesAreNotOffered()
    {
        var vm = Vm(out _);
        var ttf = TestSampleData.Files("font").Single(p => p.EndsWith(".ttf"));
        var fonts = ComposedPayload.OfFiles([ttf], cut: false);
        var text = ComposedPayload.OfFiles([Path.Combine(TestTemp.Root, "notes.txt")], cut: false);

        Assert.IsNotNull(vm.OfferDrop(new DropRequest(fonts, default)), "a font file can be dropped");
        Assert.IsNull(vm.OfferDrop(new DropRequest(text, default)), "a file that is no font is not taken");

        await vm.AcceptDropAsync(new DropRequest(fonts, default));
        Assert.AreEqual(1, vm.Fonts.Count);
        Assert.AreEqual("Nexaflow Test", vm.SelectedFont?.DisplayName, "the dropped font is selected");

        await vm.AcceptDropAsync(new DropRequest(fonts, default));
        Assert.AreEqual(1, vm.Fonts.Count, "a font already on the list is selected, not read again");
    }

    // ── Copy name / path (copy-name, copy-path) ───────────────────────────

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("copy-name")]
    [CoversNode("copy-path")]
    public void CopyNameAndPath_WithNoSelection_DoNothingRatherThanThrow()
    {
        var vm = Vm(out var shell);
        Assert.IsNull(vm.SelectedFont);

        vm.CopyNameCommand.Execute(null);
        vm.CopyPathCommand.Execute(null);
        shell.Clipboard.DidNotReceiveWithAnyArgs().WriteAsync(default(IDragPayload)!, default);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("copy-name")]
    [CoversNode("copy-path")]
    public async Task CopyName_CopiesTheFamily_AndCopyPath_HasNothingToCopyForAnInstalledFont()
    {
        var vm = Vm(out var shell);
        var installed = await ItemAsync(vm.Options);
        vm.Fonts.Add(installed);
        vm.SelectedFont = installed;

        Assert.IsTrue(installed.IsInstalled);
        Assert.IsNull(installed.SourcePath, "an installed family has no source file of its own");

        vm.CopyPathCommand.Execute(null);   // guarded — nothing to copy, and no throw
        _ = shell.Clipboard.DidNotReceiveWithAnyArgs().WriteAsync(default(IDragPayload)!, default);

        vm.CopyNameCommand.Execute(null);
        await shell.Clipboard.Received(1).WriteAsync(Arg.Is<IDragPayload>(p => p.Text() == Family), Arg.Any<CancellationToken>());
    }

    // ── Face variant chips (select-font-style) ────────────────────────────

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("select-font-style")]
    public async Task SelectFace_MovesTheSelectionMark_AndRestylesThePreview()
    {
        var item = await ItemAsync();
        var faces = item.Faces;
        Assert.IsTrue(faces.Count > 1, "an installed Segoe UI has several faces");
        Assert.AreSame(item.Representative, item.SelectedFace, "the regular face is picked first");
        Assert.AreEqual(400, item.Look!.Weight);

        var bold = faces.First(f => f.Face.Weight == 700 && f.Face.Slant == FontSlant.Upright);
        item.SelectFaceCommand.Execute(bold);

        Assert.AreSame(bold, item.SelectedFace);
        Assert.IsTrue(bold.IsSelected);
        Assert.AreEqual(1, faces.Count(f => f.IsSelected), "only one chip stays lit");
        Assert.AreEqual(700, item.Look.Weight, "the row is set in the face picked");
        Assert.AreEqual(Family, item.Look.InstalledFamily, "an installed face is drawn from the installed family, by its style");
        Assert.AreEqual(400, item.SpecimenLook!.Weight, "the specimen line stays in the family's regular face");
    }

    // ── Metadata rows (font-details-2) ────────────────────────────────────

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-details-2")]
    public async Task Details_GroupIdentityMetricsLegalAndTechnical_ForALoadableFont()
    {
        var item = await ItemAsync();

        var rows = item.Details;
        var headings = rows.Where(r => r.IsHeader).Select(r => r.Label).ToArray();
        CollectionAssert.AreEqual(
            new[] { "Identity", "Style & metrics", "Legal & licensing", "Technical" }.Select(h => Str.Get(Key(h))).ToArray(),
            headings, "rows are grouped under the four headings, in order");
        Assert.IsTrue(rows.Any(r => r.Label == Str.Get("Font.Detail.Copyright") && r.Value.Contains("Microsoft")));
        Assert.IsTrue(rows.Any(r => r.Label == Str.Get("Font.Detail.FontFile") && r.Value.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)),
            "an installed face names its file in the font store");

        static string Key(string heading) => heading switch
        {
            "Identity" => "Font.Detail.Header.Identity",
            "Style & metrics" => "Font.Detail.Header.StyleMetrics",
            "Legal & licensing" => "Font.Detail.Header.Legal",
            _ => "Font.Detail.Header.Technical",
        };
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-details-2")]
    public void Details_ForAFontThatFailedToLoad_ReportTheErrorInsteadOfMetadata()
    {
        var failed = new FontItemViewModel(LoadedFont.Failed(@"C:\fonts\broken.ttf", "Not a font file."));

        Assert.IsFalse(failed.CanRender);
        Assert.IsNull(failed.Look, "nothing to set the row in");
        Assert.IsTrue(failed.Details.Any(r => r.Value == "Not a font file."),
            "a font that won't load explains itself in the details panel rather than showing nothing");
    }

    // ── Glyph map (view-glyph, copy-glyph) ────────────────────────────────

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("view-glyph")]
    public async Task GlyphGrid_IsPaged_AndTheLabelAndPagingFlagsAgree()
    {
        var item = await ItemAsync();

        Assert.IsFalse(item.CanPrevGlyphPage, "starts on the first page");
        Assert.IsFalse(item.PrevGlyphPageCommand.CanExecute(null));
        Assert.AreEqual(500, item.GlyphSamples.Count, "Segoe UI maps well over one page");
        Assert.IsTrue(item.HasGlyphPages);
        StringAssert.Contains(item.GlyphPageLabel, "500", "the label names the page's range");
        Assert.AreEqual("U+0020", item.GlyphSamples[0].Label, "the first showable character is the space");

        item.NextGlyphPageCommand.Execute(null);
        Assert.IsTrue(item.CanPrevGlyphPage);
        Assert.IsTrue(item.PrevGlyphPageCommand.CanExecute(null), "Prev comes alive off the first page");

        item.PrevGlyphPageCommand.Execute(null);
        Assert.IsFalse(item.CanPrevGlyphPage, "paging back returns to the first page");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("view-glyph")]
    public async Task GlyphMap_ListsNoControlCodes_AndFollowsTheChosenFace()
    {
        var item = await ItemAsync();
        Assert.IsFalse(item.GlyphSamples.Any(c => c.CodePoint < 0x20 || c.CodePoint is >= 0x7F and <= 0x9F));

        item.NextGlyphPageCommand.Execute(null);
        item.SelectFaceCommand.Execute(item.Faces.First(f => !ReferenceEquals(f, item.SelectedFace)));
        Assert.AreEqual(0, item.GlyphPage, "a new face starts its map at the beginning");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("copy-glyph")]
    public async Task CopyGlyph_PutsTheCellOnTheClipboard_AndIgnoresAnEmptyOne()
    {
        var vm = Vm(out var shell);

        vm.CopyGlyphCommand.Execute(null);
        vm.CopyGlyphCommand.Execute(string.Empty);
        _ = shell.Clipboard.DidNotReceiveWithAnyArgs().WriteAsync(default(IDragPayload)!, default);

        vm.CopyGlyphCommand.Execute("\u00C4");
        await shell.Clipboard.Received(1).WriteAsync(Arg.Is<IDragPayload>(p => p.Text() == "\u00C4"), Arg.Any<CancellationToken>());
    }

    // ── Context preview (font-ai-preview) ─────────────────────────────────

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-ai-preview")]
    public async Task IdentityRows_AreTheDetailsPanelsIdentityGroup_WithoutItsHeading()
    {
        var item = await ItemAsync();

        var identity = item.IdentityRows;
        Assert.IsFalse(identity.Any(r => r.IsHeader), "the preview supplies its own layout, not a heading row");
        CollectionAssert.Contains(identity.Select(r => r.Label).ToArray(), Str.Get("Font.Detail.Family"));

        // Whatever the identity group shows in the details panel is what the preview shows — same source.
        var fromDetails = item.Details
            .SkipWhile(r => !(r.IsHeader && r.Label == Str.Get("Font.Detail.Header.Identity"))).Skip(1)
            .TakeWhile(r => !r.IsHeader)
            .Select(r => $"{r.Label}={r.Value}")
            .ToArray();
        CollectionAssert.AreEqual(fromDetails, identity.Select(r => $"{r.Label}={r.Value}").ToArray());
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-ai-preview")]
    public void IdentityRows_ForAnUnreadableFont_ExplainWhyInsteadOfBeingEmpty()
    {
        var rows = new FontItemViewModel(LoadedFont.Failed(@"C:\fonts\broken.ttf", "Not a font file.")).IdentityRows;

        Assert.AreEqual(1, rows.Count);
        Assert.AreEqual("Not a font file.", rows[0].Value);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-ai-preview")]
    public void ThePageOffersAContextPreview_ForItself()
    {
        var vm = Vm(out _);
        Assert.AreSame(vm, ((PagePreview<FontViewModel>)vm.CreateContextPreview()).Page);
    }
}
