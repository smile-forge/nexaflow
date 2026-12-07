using System.Reflection;
using System.Text;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Logs.Theming;
using Nexaflow.Features.Logs.ViewModels;
using Nexaflow.Features.Logs.Views;
using Nexaflow.IO.Common;
using Nexaflow.Search;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Editor;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The log viewer as the Avalonia shell draws it, on the shell's own application and themes: the log is read the first time the page is
/// shown and watched only while it is on screen, every control its journey names carries its AutomationId, a press in the strip beside the
/// log picks a line out for the copy button, the line numbers come and go with their toggle, a "?" search ticks the strip beside the page,
/// Ctrl+wheel zooms, and the page's colour tokens load from the dictionary its theme contribution names.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("log-viewer")]
public class LogViewTests
{
    private const string TimestampedLog =
        "2024-01-01 08:00:00 INFO  started\n" +
        "2024-01-01 08:00:01 WARN  slow\n" +
        "2024-01-01 08:00:02 ERROR boom\n" +
        "2024-01-01 08:00:03 INFO  recovered\n";

    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("logview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Sample(string content = TimestampedLog)
    {
        var path = Path.Combine(_folder, "app.log");
        File.WriteAllText(path, content, new UTF8Encoding(false));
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
    private static async Task<(LogViewModel Page, LogView View, Window Window)> OpenAsync(string path, IShellServices? shell = null)
    {
        var page = new LogViewModel(path, shell ?? Shell(), VirtualFileSystem.Instance);
        var view = new LogView(page);
        var window = Show(view);
        await page.EnsureLoadedAsync();   // the read showing the page started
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
        CollectionAssert.Contains(typeof(LogView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(LogViewModel));

    [TestMethod]
    [CoversNode("log-viewer-ui")]
    public void TheView_CarriesTheIdsItsJourneyNames_TheFilterCrossOnlyWhileAFilterIsSet() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());

        CollectionAssert.IsSubsetOf(new[]
        {
            "LogView", "Log_Document",
            "Log_HighlightFatal", "Log_HighlightError", "Log_HighlightWarning", "Log_HighlightInfo", "Log_HighlightDebug",
            "Log_HighlightTerm", "Log_Pause", "Log_Follow", "Log_CopySelected", "Log_LineNumbers", "Log_Encoding",
            "Log_FilterRegex", "Log_ZoomLabel",
            "Log_FilterStartDate", "Log_FilterStartTime", "Log_FilterEndDate", "Log_FilterEndTime", "Log_ApplyTimeFilter", "Log_ClearTimeFilter",
        }, Ids(view).ToArray());
        Assert.IsFalse(Ids(view).Contains("Log_ClearFilter"), "the filter's cross is there only while a filter is set");

        page.FilterRegex = "ERROR";
        Settle(window);
        Assert.IsTrue(Ids(view).Contains("Log_ClearFilter"));

        Named<Button>(view, "Log_ClearFilter").Command!.Execute(null);
        Settle(window);
        Assert.AreEqual(string.Empty, Named<TextBox>(view, "Log_FilterRegex").Text, "clearing it empties the pattern box");
        Assert.IsFalse(Ids(view).Contains("Log_ClearFilter"));

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("log-viewer-timestamps")]
    public void AnUnstampedLog_ShowsNoTimeRange() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync(Sample("just some words\nand some more\nno dates at all\nnor here\n"));

        Assert.IsFalse(Ids(view).Contains("Log_FilterStartTime"));
        Assert.IsFalse(Ids(view).Contains("Log_ApplyTimeFilter"));

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("log-viewer-line-select")]
    [CoversNode("log-viewer-copy-selected")]
    public void APressInTheStrip_PicksThatLineOut_ForTheCopyButton() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());
        var copy = Named<Button>(view, "Log_CopySelected");
        Assert.IsFalse(copy.IsEffectivelyEnabled, "nothing to copy yet");

        var strip = view.GetVisualDescendants().OfType<LineSelectionMargin>().Single();
        var numbers = view.GetVisualDescendants().OfType<LineNumberMargin>().Single();
        Assert.IsTrue(strip.TranslatePoint(default, window)!.Value.X < numbers.TranslatePoint(default, window)!.Value.X, "the strip stands at the page's edge, outside the numbers");
        var firstLine = Surface(view).LinesShown().First();
        var at = strip.TranslatePoint(new Point(strip.Bounds.Width / 2, firstLine.Top + firstLine.Height / 2), window)!.Value;

        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Settle(window);

        CollectionAssert.AreEqual(new[] { page.FirstLineNumber - 1 + firstLine.Number }, page.SelectedLineNumbers.ToArray(), "the line beside the press");
        Assert.IsTrue(copy.IsEffectivelyEnabled);
        StringAssert.Contains(copy.Content as string, "1", "the button counts what it copies");

        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Settle(window);
        Assert.AreEqual(0, page.SelectedLineCount, "a second press lets it go");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("log-viewer-line-numbers")]
    public void TheLineNumbers_ComeAndGoWithTheirToggle() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());
        var numbers = view.GetVisualDescendants().OfType<LineNumberMargin>().Single();

        Assert.IsTrue(numbers.IsEffectivelyVisible, "on from the start: a log's lines are told apart by their numbers");
        Assert.AreEqual(page.FirstLineNumber, numbers.FirstNumber);

        Named<ToggleButton>(view, "Log_LineNumbers").IsChecked = false;
        Settle(window);
        Assert.IsFalse(page.ShowLineNumbers);
        Assert.IsFalse(numbers.IsEffectivelyVisible);

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("log-viewer-search")]
    [CoversNode("log-viewer-search-ticks")]
    public void AShownSearch_TicksTheStripBesideThePage() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());

        var outcome = await page.SearchAsync(new SearchRequest("INFO"), display: true, CancellationToken.None);
        Settle(window);

        Assert.AreEqual(2, outcome.MatchCount);
        Assert.AreEqual(2, page.MiniMapMarks.Count, "a tick for each line found");
        Assert.AreEqual(2, view.GetVisualDescendants().OfType<MiniMapStrip>().Single().Marks!.Count, "drawn in the strip");
        Assert.IsTrue(Ids(view).Contains("Log_SearchStatus"), "and the status bar's chip says what was found");

        page.ClearSearchCommand.Execute(null);
        Settle(window);
        Assert.AreEqual(0, page.MiniMapMarks.Count, "dismissing it takes the ticks away");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("log-viewer-watch")]
    public void TheLogIsReadOnce_AndWatchedOnlyWhileThePageIsOnScreen() => HeadlessShell.RunAsync(async () =>
    {
        var watch = Substitute.For<IFileWatch>();
        var shell = Shell(watch);
        var path = Sample();
        var (page, view, first) = await OpenAsync(path, shell);
        await Until(first, () => shell.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IShellServices.WatchFile)), "the log is watched once read");

        watch.ClearReceivedCalls();
        first.Content = null;
        Settle(first);
        watch.Received().Enabled = false;

        var second = Show(view);
        Settle(second);
        watch.Received().Enabled = true;
        shell.Received(1).WatchFile(path, Arg.Any<Action>());
        Assert.AreEqual(TimestampedLog, page.Document.ToString(), "showing the page again reads nothing — the watch brings a change");

        view.Dispose();
        watch.Received(1).Dispose();
        first.Close();
        second.Close();
    });

    [TestMethod]
    [CoversNode("log-viewer-zoom")]
    public void CtrlWheelOverTheLog_ZoomsIt_AndAPlainWheelDoesNot() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());
        var over = Surface(view).TranslatePoint(new Point(200, 20), window)!.Value;

        window.MouseWheel(over, new Vector(0, 1), RawInputModifiers.None);
        Settle(window);
        Assert.AreEqual(100, page.Zoom.Percent, "a plain wheel scrolls");

        window.MouseWheel(over, new Vector(0, 1), RawInputModifiers.Control);
        Settle(window);
        Assert.AreEqual(110, page.Zoom.Percent, "Ctrl+wheel zooms");
        Assert.AreEqual(page.Zoom.FontSize, Surface(view).BaseFontSize, "and the log is drawn at that size");

        view.Dispose();
        window.Close();
    });

    [TestMethod]
    [CoversNode("log-viewer-level-highlight")]
    public void TheThemeContribution_NamesADictionaryHoldingEveryTokenThePageDrawsWith()
    {
        var uri = new LogsThemeContribution().ResourceDictionaryUris.Single();
        var tokens = (ResourceDictionary)AvaloniaXamlLoader.Load(uri);

        foreach (var key in new[]
                 {
                     "Log.Fatal", "Log.Error", "Log.Warning", "Log.Info", "Log.Debug",
                     "Log.Fatal.Pip", "Log.Error.Pip", "Log.Warning.Pip", "Log.Info.Pip", "Log.Debug.Pip",
                     "Log.Selection", "Log.SelectionHover", "Log.SelectionLine", "Log.Filter", "Log.Term",
                 })
            Assert.IsTrue(tokens.ContainsKey(key), $"{key} is in the contributed dictionary");
    }
}
