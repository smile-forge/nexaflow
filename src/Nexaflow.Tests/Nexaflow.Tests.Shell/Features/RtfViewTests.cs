using System.Reflection;
using System.Text;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Rtf.ViewModels;
using Nexaflow.Features.Rtf.Views;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Search;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The rich-text page as the Avalonia shell draws it, on the shell's own application and themes: the document is read the first time the
/// page is shown and watched only while it is on screen, every control its journey names carries its AutomationId, a "?" search lights up
/// the words the surface draws and the strip beside them, a file that is not RTF says why in place of the document, Ctrl+wheel zooms,
/// Print hands the shell the document as it is drawn, and closing the page lets go of the file.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("rtf-viewer")]
public class RtfViewTests
{
    private const string Letter = @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0 Arial;}}\pard Dear {\b Ada},\par The caf\'e9 opens at nine for Ada.\par}";

    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("rtfview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Sample(string content = Letter)
    {
        var path = Path.Combine(_folder, "letter.rtf");
        File.WriteAllText(path, content, Encoding.Latin1);
        return path;
    }

    private static IShellServices Shell(IFileWatch? watch = null)
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>()).Returns(call => call.Arg<Func<Task<SearchOutcome>>>()());
        shell.WatchFile(Arg.Any<string>(), Arg.Any<Action>()).Returns(watch ?? Substitute.For<IFileWatch>());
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
        for (var turn = 0; turn < 50 && !done(); turn++)
        {
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    /// <summary>The page over <paramref name="path"/>, shown and read.</summary>
    private static async Task<(RtfViewModel Page, RtfView View, Window Window)> OpenAsync(string path, IShellServices? shell = null, IPrinting? printing = null)
    {
        var page = new RtfViewModel(path, shell ?? Shell(), VirtualFileSystem.Instance, printing);
        var view = new RtfView(page);
        var window = Show(view);
        await page.LoadAsync();   // the read showing the page started, off the UI thread
        Settle(window);
        return (page, view, window);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static NexaTextSurface Surface(Control view) => view.GetVisualDescendants().OfType<NexaTextSurface>().Single();

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(RtfView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(RtfViewModel));

    [TestMethod]
    [CoversNode("rtf-viewer-ui")]
    public void TheView_CarriesTheIdsItsJourneyNames_AndTheSearchBarOnlyWhileASearchIsShown() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());

        CollectionAssert.IsSubsetOf(new[] { "RtfView", "Rtf_Document", "Rtf_Print", "Rtf_ZoomLabel" }, Ids(view).ToArray());
        Assert.IsFalse(Ids(view).Contains("Rtf_SearchStatus"), "the search bar is there only while a search is shown");

        await page.SearchAsync(new SearchRequest("Ada"), display: true, CancellationToken.None);
        Settle(window);
        CollectionAssert.IsSubsetOf(new[] { "Rtf_SearchStatus", "Rtf_SearchPrevious", "Rtf_SearchNext", "Rtf_SearchClear" }, Ids(view).ToArray());

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("rtf-find")]
    public void AShownSearch_LightsUpTheWordsTheSurfaceDraws_AndTheStripBesideThem() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());

        var outcome = await page.SearchAsync(new SearchRequest("Ada"), display: true, CancellationToken.None);
        Settle(window);

        Assert.AreEqual(2, outcome.MatchCount, "the drawn words, never the RTF's control words");
        Assert.AreEqual(2, Surface(view).Found.Count, "lit up on the page");
        Assert.AreEqual(2, page.MiniMapMarks.Count, "and marked in the strip beside it");

        page.FindNextMatchCommand.Execute(null);
        Assert.AreEqual(1, Surface(view).At, "the bar steps through them");

        page.ClearSearchCommand.Execute(null);
        Settle(window);
        Assert.AreEqual(0, Surface(view).Found.Count, "and dismissing it puts them out");
        Assert.AreEqual(0, page.MiniMapMarks.Count);

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("rtf-viewer-error")]
    public void AFileThatIsNotRtf_SaysWhyInPlaceOfTheDocument() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample("Just some words, saved with the wrong name."));

        Assert.IsTrue(page.HasError);
        Assert.IsFalse(Surface(view).IsEffectivelyVisible, "no document to draw");
        var reason = view.GetVisualDescendants().OfType<SelectableTextBlock>().Single(t => t.Text == page.ErrorMessage);
        Assert.IsTrue(reason.IsEffectivelyVisible, "the reason stands where the document would");
        Assert.IsFalse(Named<Button>(view, "Rtf_Print").IsEffectivelyEnabled, "nothing to print");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("rtf-reload")]
    public void TheFileIsReadOnce_AndWatchedOnlyWhileThePageIsOnScreen() => HeadlessShell.RunAsync(async () =>
    {
        var watch = Substitute.For<IFileWatch>();
        var shell = Shell(watch);
        var path = Sample();
        var (page, view, first) = await OpenAsync(path, shell);
        await Until(first, () => shell.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IShellServices.WatchFile)), "the file is watched once read");
        Settle(first);
        watch.Received().Enabled = true;

        // Written meanwhile: a page that read the file again as it moved would show this.
        File.WriteAllText(path, @"{\rtf1\ansi\pard Dear Grace,\par}", Encoding.Latin1);

        watch.ClearReceivedCalls();
        first.Content = null;
        Settle(first);
        watch.Received().Enabled = false;

        var second = Show(view);
        Settle(second);
        watch.Received().Enabled = true;
        StringAssert.Contains(page.Words, "Ada", "showing the page again reads nothing — the watch brings a change");
        shell.Received(1).WatchFile(path, Arg.Any<Action>());

        view.Dispose();
        watch.Received(1).Dispose();
        first.Close();
        second.Close();
    });

    [TestMethod]
    [CoversNode("rtf-viewer-zoom")]
    public void CtrlWheelOverTheDocument_ZoomsIt_AndAPlainWheelDoesNot() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());
        var over = Surface(view).TranslatePoint(new Point(200, 200), window)!.Value;

        window.MouseWheel(over, new Vector(0, 1), RawInputModifiers.None);
        Settle(window);
        Assert.AreEqual(100, page.Zoom.Percent, "a plain wheel scrolls");

        window.MouseWheel(over, new Vector(0, 1), RawInputModifiers.Control);
        Settle(window);
        Assert.AreEqual(110, page.Zoom.Percent, "Ctrl+wheel zooms");
        Assert.AreEqual(page.Zoom.FontSize, Surface(view).BaseFontSize, "and the document is drawn at that size");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("rtf-print")]
    public void Print_HandsTheShellTheDocumentAsItIsDrawn() => HeadlessShell.RunAsync(async () =>
    {
        var printing = Substitute.For<IPrinting>();
        printing.PrintAsync(Arg.Any<IPrintable>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(PrintOutcome.Printed));
        var (page, view, window) = await OpenAsync(Sample(), printing: printing);

        var print = Named<Button>(view, "Rtf_Print");
        Assert.IsTrue(print.IsEffectivelyEnabled);
        print.Command!.Execute(null);
        Settle(window);

        await printing.Received(1).PrintAsync(Arg.Is<IPrintable>(p => p.Title == page.FileName), Arg.Any<CancellationToken>());

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("rtf-print")]
    public void WithNoPrinting_PrintIsThereButCannotBePressed() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync(Sample());

        Assert.IsFalse(Named<Button>(view, "Rtf_Print").IsEffectivelyEnabled);

        view.Dispose();
        window.Close();
    });
}
