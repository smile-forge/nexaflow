using System.Reflection;
using System.Text.Json;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Notebook.ViewModels;
using Nexaflow.Features.Notebook.Views;
using Nexaflow.IO.Common;
using Nexaflow.Search;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;
using Nexaflow.Session;
using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Notebook page as the Avalonia shell draws it, on the shell's own application and themes: the notebook is read when the page is first
/// shown; each kind of cell is drawn by its own template — markdown rendered, code laid out in the kernel's language beside its execution
/// label, with the outputs stored with it beneath; every control its journey names carries its AutomationId; a "?" search marks the matched
/// words in every cell it hit, and stepping brings each into view; an outline line brings its cell to the top; a wheel over a wide code cell
/// still scrolls the page while Ctrl+wheel zooms every cell; and closing the page lets go of the view-model.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("notebook-ui")]
public class NotebookViewTests
{
    /// <summary>A 1×1 PNG, as a kernel would store a plot.</summary>
    private const string Png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";

    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("notebookview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>A notebook of <paramref name="cells"/> (nbformat cell objects), written beside the test.</summary>
    private string Notebook(params object[] cells)
    {
        var path = Path.Combine(_folder, "book.ipynb");
        File.WriteAllText(path, JsonSerializer.Serialize(new
        {
            metadata = new { kernelspec = new { language = "python" } },
            nbformat = 4,
            cells,
        }));
        return path;
    }

    private static object Markdown(string source) => new { cell_type = "markdown", source };

    private static object Code(string source, int? run = null, params object[] outputs) =>
        new { cell_type = "code", execution_count = run, source, outputs };

    /// <summary>Prose enough to push what follows below the screen.</summary>
    private static object[] Filler(int count) =>
        [.. Enumerable.Range(1, count).Select(n => Markdown($"## Section {n}\n\nA paragraph of prose that takes its room on the page."))];

    private static NotebookViewModel Page(string path)
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>()).Returns(call => call.Arg<Func<Task<SearchOutcome>>>()());
        shell.RunOnUiAsync(Arg.Any<Func<Task<bool>>>()).Returns(call => call.Arg<Func<Task<bool>>>()());
        return new NotebookViewModel(path, shell, VirtualFileSystem.Instance);
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1400, Height = 800, Content = view };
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
        for (var turn = 0; turn < 50 && !done(); turn++)
        {
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            await Task.Delay(1);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    /// <summary>The page shown and its notebook read.</summary>
    private static async Task<(NotebookView View, Window Window)> Open(NotebookViewModel page)
    {
        var view = new NotebookView(page);
        var window = Show(view);
        await Until(window, () => page.IsLoaded, "the notebook is read once the page is shown");
        Settle(window);
        return (view, window);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static ScrollViewer Scroller(NotebookView view) => view.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "CellScroller");

    /// <summary>The surface drawing the cell at <paramref name="index"/>, once the list has made it.</summary>
    private static NexaTextSurface? CellSurface(NotebookView view, int index) =>
        view.GetVisualDescendants().OfType<ItemsControl>().First(c => c.Name == "CellList")
            .ContainerFromIndex(index)?.GetVisualDescendants().OfType<NexaTextSurface>().FirstOrDefault();

    /// <summary>Whether <paramref name="control"/> stands inside the cells' viewport.</summary>
    private static bool OnScreen(NotebookView view, Control control)
    {
        var scroller = Scroller(view);
        return control.TranslatePoint(default, scroller) is { } at && at.Y >= -1 && at.Y < scroller.Viewport.Height;
    }

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(NotebookView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(NotebookViewModel));

    [TestMethod]
    [CoversNode("notebook-outline-entries")]
    public void TheView_CarriesTheIdsItsJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Notebook(Markdown("# Circles"), Code("class Circle:\n    def area(self):\n        return 1\n", 1)));
        var (view, _) = await Open(page);

        CollectionAssert.IsSubsetOf(new[] { "NotebookView", "Notebook_Cells", "Notebook_Outline", "Notebook_ZoomLabel" }, Ids(view).ToArray());
        Assert.IsFalse(Ids(view).Contains("Notebook_SearchStatus"), "the search chip is there only while a search is");
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("notebook-markdown-cell")]
    [CoversNode("notebook-code-cell")]
    public void EachCellIsDrawnByItsOwnTemplate() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Notebook(Markdown("# Circles\n\nA tiny sample."), Code("import math\n", 3)));
        var (view, _) = await Open(page);

        var prose = CellSurface(view, 0)!;
        Assert.AreEqual(ContentLanguages.MarkdownLanguage, prose.WrittenIn, "markdown is rendered as a document");
        StringAssert.Contains(prose.Document.ToString(), "# Circles");

        var code = CellSurface(view, 1)!;
        Assert.AreEqual("python", code.WrittenIn, "code is laid out, and coloured, in the kernel's language");
        Assert.IsTrue(code.UnlimitedWidth, "a long line slides sideways rather than wrapping, as code reads");
        Assert.AreNotSame(Scroller(view), code.FindAncestorOfType<ScrollViewer>(), "inside a scroller of its own, which slides only sideways");
        Assert.IsTrue(view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "In [3]" && t.IsEffectivelyVisible),
                      "beside its execution label");
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("notebook-code-cell")]
    public void ACodeCellsOutputsAreDrawnBeneathIt() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Notebook(Code("plot()", 1,
            new { output_type = "stream", name = "stdout", text = "drawing the plot\n" },
            new { output_type = "error", ename = "ValueError", evalue = "bad", traceback = new[] { "\u001b[0;31mValueError\u001b[0m: bad" } },
            new { output_type = "display_data", data = new Dictionary<string, string> { ["text/plain"] = "<Figure size 1x1>", ["image/png"] = Png } })));
        var (view, _) = await Open(page);

        var printed = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("printed") && b.IsEffectivelyVisible)
                          .Select(b => (Border: b, Text: b.GetVisualDescendants().OfType<NexaTextSurface>().Single().Document.ToString())).ToList();
        Assert.IsTrue(printed.Any(p => p.Text == "drawing the plot"), "what the code printed — without the blank row its line break would leave");
        Assert.IsTrue(printed.Any(p => p.Border.Classes.Contains("error") && p.Text.StartsWith("ValueError: bad")), "the error, set apart");
        Assert.IsFalse(printed.Any(p => p.Text.Contains("<Figure")), "the picture's caption is not drawn beside the picture");
        Assert.IsTrue(printed.All(p => p.Border.GetVisualDescendants().OfType<NexaTextSurface>().Single().WrittenIn == "text"),
                      "printed text is set as text, in the face and size of the code above it");

        var picture = view.GetVisualDescendants().OfType<Image>().Single(i => i.IsEffectivelyVisible);
        Assert.IsInstanceOfType<Bitmap>(picture.Source, "the plot the kernel stored is drawn");
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("notebook-search")]
    public void ASearch_MarksTheMatchedWordsInEveryCellItHit_AndBringsTheFirstIntoView() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Notebook([Markdown("# alpha notes"), .. Filler(30), Code("x = alpha\nprint(alpha)", 1)]));
        var (view, window) = await Open(page);

        await page.SearchAsync(SearchSyntax.ParseRequest("alpha"), display: true, default);
        Settle(window);

        Assert.AreEqual(1, CellSurface(view, 0)!.Found.Count, "the word is marked in the rendered prose");
        Assert.IsTrue(Ids(view).Contains("Notebook_SearchStatus"), "and the chip says the search is up");

        page.FindNextMatchCommand.Execute(null);
        await Until(window, () => CellSurface(view, 31) is { } code && code.Found.Count == 2 && OnScreen(view, code),
                    "stepping brings the code cell far below into view, both its matches marked");
        Assert.AreEqual(0, CellSurface(view, 31)!.At, "the first of them the one looked at");

        page.ClearSearchCommand.Execute(null);
        Settle(window);
        Assert.AreEqual(0, CellSurface(view, 31)!.Found.Count, "clearing takes the marks away");
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("notebook-outline-entries")]
    public void AnOutlineLine_BringsItsCellToTheTop() => HeadlessShell.RunAsync(async () =>
    {
        // Prose after it too: the last cell can only come as high as the end of the page lets it.
        var page = Page(Notebook([.. Filler(40), Code("def total_area(circles):\n    return 0\n", 2), .. Filler(20)]));
        var (view, window) = await Open(page);

        page.ShowOutlineEntryCommand.Execute(page.Outline.Last());
        await Until(window, () => CellSurface(view, 40) is { } cell && OnScreen(view, cell) && cell.TranslatePoint(default, Scroller(view))!.Value.Y < 60,
                    "the cell the line names is made and brought to the top of the page, not just anywhere on it");
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("notebook-code-cell")]
    public void AWheelOverAWideCodeCell_StillScrollsThePage() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Notebook([Code("x = '" + new string('w', 600) + "'", 1), .. Filler(30)]));
        var (view, window) = await Open(page);
        var code = CellSurface(view, 0)!;
        var over = code.TranslatePoint(new Point(20, 8), window)!.Value;

        window.MouseWheel(over, new Vector(0, -1), RawInputModifiers.None);
        Settle(window);

        Assert.IsTrue(Scroller(view).Offset.Y > 0, "the code slides sideways, but a wheel down is the page's");
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("notebook-cells")]
    public void CtrlWheel_ZoomsEveryCell_AndCtrl0PutsItBack() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Notebook(Markdown("# Circles"), Code("x = 1", 1)));
        var (view, window) = await Open(page);

        window.MouseWheel(new Point(300, 100), new Vector(0, 1), RawInputModifiers.Control);
        Settle(window);

        Assert.AreEqual(110, page.Zoom.Percent, "Ctrl+wheel up zooms in a step");
        Assert.AreEqual(page.Zoom.FontSize, CellSurface(view, 0)!.BaseFontSize, "the prose drawn at the zoomed size");
        Assert.AreEqual(page.Zoom.FontSize, CellSurface(view, 1)!.BaseFontSize, "and the code");

        CellSurface(view, 0)!.Focus();
        window.KeyPress(Key.D0, RawInputModifiers.Control, PhysicalKey.Digit0, "0");
        Settle(window);
        Assert.AreEqual(100, page.Zoom.Percent, "Ctrl+0 puts it back");
        view.Dispose();
    });

    [TestMethod]
    public void ClosingThePage_LetsGoOfTheViewModel() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(Notebook([.. Filler(40), Code("def f():\n    pass\n", 1)]));
        var (view, window) = await Open(page);

        view.Dispose();
        page.ShowOutlineEntryCommand.Execute(page.Outline.Last());
        Settle(window);

        Assert.AreEqual(0, Scroller(view).Offset.Y, "a closed page no longer answers its view-model");
    });
}
