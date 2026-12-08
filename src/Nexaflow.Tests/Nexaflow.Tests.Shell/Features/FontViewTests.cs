using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using NSubstitute;

using Nexaflow.Features.Common;
using Nexaflow.Features.Font.Models;
using Nexaflow.Features.Font.ViewModels;
using Nexaflow.Features.Font.Views;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Font page as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names carries
/// its AutomationId; a font read from a file is drawn in that very face, from its own bytes, and let go when the page closes; a face
/// chip re-sets the row; the glyph map pages and copies a cell; Delete removes the selected row; the picker overlay lists the
/// installed families set in themselves and adds the one picked; and the context preview shows each font's identity and sample.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("font-ui")]
public class FontViewTests
{
    private const string FixtureFamily = "Nexaflow Test";

    private static readonly InstalledFonts Installed = new();

    private static string Sample(string extension) => TestSampleData.Files("font").Single(p => p.EndsWith(extension));

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1100, Height = 760, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var waited = 0; waited < 150 && !done(); waited++)
        {
            await Task.Delay(30);
            Settle(window);
        }
        Assert.IsTrue(done(), because);
    }

    private static async Task<(FontViewModel Page, FontView View, Window Window, IShellServices Shell)> OpenAsync(params string[] paths)
    {
        var shell = Substitute.For<IShellServices>();
        var page = new FontViewModel(paths, shell, VirtualFileSystem.Instance, Installed);
        await page.Loaded;
        var view = new FontView(page);
        var window = Show(view);
        return (page, view, window, shell);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static List<string> VisibleTexts(Control root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();

    private static void Invoke(Button button) => ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(button)).Invoke();

    /// <summary>The visible text block showing <paramref name="text"/>.</summary>
    private static TextBlock Showing(Control root, string text) =>
        root.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Text == text);

    /// <summary>The face the font manager draws <paramref name="block"/> with.</summary>
    private static GlyphTypeface DrawnWith(TextBlock block)
    {
        Assert.IsTrue(FontManager.Current.TryGetGlyphTypeface(
            new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch), out var face));
        return face!;
    }

    [TestMethod]
    public void TheViews_DrawThePageThePickerAndThePreview()
    {
        CollectionAssert.Contains(typeof(FontView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(FontViewModel));
        Assert.AreEqual(typeof(FontPickerViewModel), typeof(FontPickerView).GetCustomAttribute<ViewForAttribute>()?.ModelType,
            "the shell's overlay host finds the picker's view by the model the page shows");
        Assert.AreEqual(typeof(PagePreview<FontViewModel>), typeof(FontContextPreview).GetCustomAttribute<ViewForAttribute>()?.ModelType,
            "the shell finds the preview's view by the model the page hands it");
    }

    [TestMethod]
    [CoversNode("font-compare")]
    public void ABlankPage_ShowsTheEmptyState_AndTheIdsTheJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window, _) = await OpenAsync();

        var ids = Ids(view);
        foreach (var id in new[] { "FontView", "FontPreviewInput", "FontSizeSlider", "FontAddButton", "FontList" })
            Assert.IsTrue(ids.Contains(id), $"{id} is drawn");
        CollectionAssert.Contains(VisibleTexts(view), "No fonts yet");
        Assert.IsFalse(ids.Contains("FontDetailsPanel"), "nothing selected, no details");
        window.Close();
    });

    [TestMethod]
    [CoversNode("font-open")]
    [CoversNode("font-compare")]
    public void AFontFile_IsDrawnInItsOwnFace_FromItsBytes_AndLetGoWhenThePageCloses() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(Sample(".woff"));
        await Until(window, () => Ids(view).Contains("FontDetailsPanel"), "the opened font is selected, its details shown");

        var preview = Showing(view, page.Options.PreviewText);
        StringAssert.StartsWith(preview.FontFamily.Name, FixtureFamily, "the row names the face's own family");
        Assert.AreEqual(FixtureFamily, DrawnWith(preview).FamilyName, "and the font manager draws it from the file's face, not a fallback");
        Assert.AreEqual(page.Options.PreviewSizeDip, preview.FontSize);

        foreach (var id in new[] { "FontRemoveButton", "FontCopyName", "FontCopyPath", "FontFaceChip", "FontGlyphMap" })
            Assert.IsTrue(Ids(view).Contains(id), $"{id} is drawn");

        var look = page.SelectedFont!.Look!;
        view.Dispose();
        Assert.IsNull(FontLooks.FamilyOf(look), "closing the page takes the file's face out of the font manager");
        window.Close();
    });

    [TestMethod]
    [CoversNode("font-picker")]
    public void ThePicker_ListsTheInstalledFamiliesSetInThemselves_AndAddsTheOnePicked() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, pageWindow, shell) = await OpenAsync();
        FontPickerViewModel? picker = null;
        shell.When(s => s.ShowOverlay(Arg.Any<object>())).Do(call => picker = call.Arg<object>() as FontPickerViewModel);

        Invoke(Named<Button>(view, "FontAddButton"));
        Assert.IsNotNull(picker, "Add font opens the picker overlay");
        await picker.Loaded;

        var overlay = new FontPickerView(picker);
        var window = Show(overlay);
        foreach (var id in new[] { "FontPickerSearch", "FontPickerList", "FontPickerLoadFile", "FontPickerCancel" })
            Assert.IsTrue(Ids(overlay).Contains(id), $"{id} is drawn");
        Assert.IsTrue(Named<TextBox>(overlay, "FontPickerSearch").IsFocused, "the search box takes the keyboard as the panel opens");

        Named<TextBox>(overlay, "FontPickerSearch").Text = "Segoe UI";
        Settle(window);
        var row = Named<Button>(overlay, "FontPickerRow");
        var sample = row.GetVisualDescendants().OfType<TextBlock>().Last();
        Assert.AreEqual("Segoe UI", sample.FontFamily.Name, "each family's sample is set in that family");

        Invoke(row);
        Assert.AreEqual("Segoe UI", page.SelectedFont?.DisplayName, "the picked family joins the comparison, selected");
        shell.Received(1).CloseOverlay();
        window.Close();
        pageWindow.Close();
    });

    [TestMethod]
    [CoversNode("select-font-style")]
    public void AFaceChip_SetsTheRowInThatFace() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();
        var item = new FontItemViewModel(LoadedFont.Installed("Segoe UI", Installed));
        item.AttachOptions(page.Options);
        page.Fonts.Add(item);
        page.SelectedFont = item;
        await item.LoadFacesAsync();
        Settle(window);

        var preview = Showing(view, page.Options.PreviewText);
        Assert.AreEqual(FontWeight.Normal, preview.FontWeight);

        var bold = view.GetVisualDescendants().OfType<Button>()
            .First(b => AutomationProperties.GetAutomationId(b) == "FontFaceChip" && b.DataContext is FontFaceViewModel { Face: { Weight: 700, Slant: FontSlant.Upright } });
        Invoke(bold);
        Settle(window);

        Assert.AreEqual(FontWeight.Bold, preview.FontWeight, "the row is set in the face picked");
        Assert.AreEqual(700, (int)DrawnWith(preview).Weight, "and drawn by its bold face");
        Assert.IsTrue(bold.Classes.Contains("selected"), "the picked chip takes the accent");
        window.Close();
    });

    [TestMethod]
    [CoversNode("view-glyph")]
    [CoversNode("copy-glyph")]
    public void TheGlyphMap_PagesThroughTheFace_AndAPressedCellIsCopied() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, shell) = await OpenAsync(Sample(".ttf"));
        await Until(window, () => Ids(view).Contains("FontDetailsPanel"), "the opened font is selected");

        Named<Expander>(view, "FontGlyphMap").IsExpanded = true;
        Settle(window);

        var cells = view.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetAutomationId(b) == "FontGlyphCell").ToList();
        Assert.AreEqual(62, cells.Count, "the fixture maps its digits and both alphabets — one page");
        Assert.IsFalse(Ids(view).Contains("FontGlyphNextPage"), "one page needs no pager");
        Assert.AreEqual("U+0030", AutomationProperties.GetName(cells[0]), "a cell is named by its code point");

        var glyph = cells[0].GetVisualDescendants().OfType<TextBlock>().Single();
        Assert.AreEqual(FixtureFamily, DrawnWith(glyph).FamilyName, "the cell is set in the face");

        Invoke(cells[0]);
        await shell.Clipboard.Received(1).WriteAsync(Arg.Is<IDragPayload>(p => p.Text() == "0"), Arg.Any<CancellationToken>());
        window.Close();
    });

    [TestMethod]
    [CoversNode("remove-font")]
    public void Delete_OnTheList_RemovesTheSelectedFont() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync(Sample(".ttf"), Sample(".woff"));
        await Until(window, () => page.SelectedFont is not null, "the first font is selected");
        Assert.AreEqual(2, page.Fonts.Count);

        var list = view.FindControl<ListBox>("FontList")!;
        list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete, Source = list });
        Settle(window);

        Assert.AreEqual(1, page.Fonts.Count, "Delete removes the selected row");
        Assert.AreSame(page.Fonts[0], page.SelectedFont, "and the one left is selected");
        window.Close();
    });

    [TestMethod]
    [CoversNode("font-ai-preview")]
    public void ThePreview_ShowsEachFontsIdentity_AndItsSampleInItsFace() => HeadlessShell.RunAsync(async () =>
    {
        var (page, _, pageWindow, _) = await OpenAsync(Sample(".ttf"));
        await Until(pageWindow, () => page.SelectedFont?.SelectedFace is not null, "the font is selected");

        var preview = new FontContextPreview((PagePreview<FontViewModel>)page.CreateContextPreview());
        var window = Show(preview);

        var shown = VisibleTexts(preview);
        CollectionAssert.Contains(shown, FixtureFamily, "the identity rows");
        var sample = Showing(preview, "abcde");
        Assert.AreEqual(FixtureFamily, DrawnWith(sample).FamilyName, "the sample is set in the font");
        window.Close();
        pageWindow.Close();
    });
}
