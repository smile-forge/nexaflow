using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Help;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Help;
using Nexaflow.Features.Help.Views;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;
using Nexaflow.Session;

using Page = Nexaflow.Features.Common.Page;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Help page as the Avalonia shell draws it, on the shell's own application and themes, over help pages of the test's own: every
/// control its journey and its help page name carries its AutomationId; typing searches the page shown — marked on its surface — and then
/// every other page, listed under the box; Enter steps and Esc clears; the arrow keys walk the other pages without opening them, and Enter
/// or a click opens one with the search carried over; Ctrl+F finds the box from anywhere in the pane; Ctrl+wheel zooms the page's text; and
/// closing the page lets go of the surface it was handed.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("help-pane")]
public class HelpViewTests
{
    /// <summary>A Help page pointed at <paramref name="topic"/>, its typing pause held until the test lets it come.</summary>
    private static HelpViewModel Page(out HeldPause typing, string? topic = "Text")
    {
        HeldPause? held = null;
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>())
             .Returns(call => held = new HeldPause(call.Arg<Action>()));

        var pages = new Pages();
        var page = new Page { PageKind = IHelpPageModel.PageKind, PageParams = topic is null ? [] : new() { ["topic"] = topic } };
        var model = new HelpViewModel(pages, new HelpPictures(pages), shell, page);
        typing = held!;
        return model;
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 900, Height = 700, Content = view };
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

    /// <summary>Turns the dispatcher until <paramref name="done"/> holds — so many turns of it, not so much time. Only for what the UI thread
    /// does itself (layout, input, focus); work that leaves it, as the other pages' search does, is awaited on its own task.</summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var turn = 0; turn < 50 && !done(); turn++)
        {
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static NexaTextSurface Surface(Control view) => view.GetVisualDescendants().OfType<NexaTextSurface>().Single();

    /// <summary>Types <paramref name="text"/> in the search box and lets typing pause, so the search runs as the reader's would.</summary>
    private static async Task Search(Window window, HelpView view, HelpViewModel page, HeldPause typing, string text)
    {
        Named<TextBox>(view, "Help_SearchBox").Text = text;
        Settle(window);
        typing.Pause();
        Assert.IsTrue(page.IsSearchActive, "the search runs once typing pauses");

        await page.OtherResultsListed;
        Settle(window);
        Assert.IsTrue(page.HasOtherResults, "and finds the other pages");
    }

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(HelpView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(HelpViewModel));

    [TestMethod]
    [CoversNode("help-search-chip")]
    public void TheView_CarriesTheIdsItsJourneyAndHelpPageName() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(out var typing);
        var view = new HelpView(page);
        var window = Show(view);

        CollectionAssert.IsSubsetOf(new[] { "Help_SearchBox", "Help_IndexButton", "Help_Document" }, Ids(view).ToArray());
        Assert.IsFalse(Ids(view).Contains("Help_OtherResults"), "the other pages are listed only once a search finds them");

        await Search(window, view, page, typing, "pane");

        CollectionAssert.IsSubsetOf(new[]
        {
            "Help_OtherResults", "Help_SearchStatus", "Help_SearchMatchCount", "Help_SearchPrevious", "Help_SearchNext", "Help_SearchClear",
        }, Ids(view).ToArray());
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("help-search-box")]
    public void Typing_MarksThePageShown_AndListsEveryOtherPageItFinds() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(out var typing);
        var view = new HelpView(page);
        var window = Show(view);

        await Search(window, view, page, typing, "pane");

        Assert.AreEqual(2, Surface(view).Found.Count, "both of the page's own matches are marked on it");
        Assert.AreEqual(2, page.SearchMatchCount, "and counted beside the box");
        Assert.AreEqual("Markdown", page.OtherResults.Single().Topic.Topic, "the other page it is on is listed, the page shown is not");

        Named<TextBox>(view, "Help_SearchBox").Text = "";
        Settle(window);
        Assert.IsFalse(page.IsSearchActive, "emptied, the search ends at once, with no pause to wait for");
        Assert.AreEqual(0, Surface(view).Found.Count);
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("help-search-box")]
    public void EnterInTheBox_SearchesThenSteps_AndEscClears() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(out _);
        var view = new HelpView(page);
        var window = Show(view);
        var box = Named<TextBox>(view, "Help_SearchBox");
        box.Focus();
        box.Text = "pane";
        Settle(window);

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await Until(window, () => page.IsSearchActive, "Enter searches at once, without waiting for typing to pause");
        var first = Surface(view).At;

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle(window);
        Assert.AreNotEqual(first, Surface(view).At, "Enter again steps to the next match");

        window.KeyPress(Key.Enter, RawInputModifiers.Shift, PhysicalKey.Enter, null);
        Settle(window);
        Assert.AreEqual(first, Surface(view).At, "and Shift+Enter back");

        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Settle(window);
        Assert.AreEqual("", page.SearchText, "Esc clears the box");
        Assert.IsFalse(page.IsSearchActive, "and ends the search");
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("help-other-results")]
    public void TheArrowKeysWalkTheOtherPages_AndEnterOpensOne_WithTheSearchCarriedOver() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(out var typing);
        var view = new HelpView(page);
        var window = Show(view);
        await Search(window, view, page, typing, "pane");

        Named<TextBox>(view, "Help_SearchBox").Focus();
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.ArrowDown, null);
        Settle(window);
        var results = Named<ListBox>(view, "Help_OtherResults");
        Assert.AreEqual(0, results.SelectedIndex, "Down from the box reaches the first page it found");
        Assert.IsTrue(results.IsKeyboardFocusWithin);
        Assert.AreEqual("Text", page.Topic, "reaching a page opens nothing");

        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        await Until(window, () => page.Topic == "Markdown", "Enter opens it");
        Assert.IsTrue(page.IsPinned, "a page the reader opened in help stays where they took it");
        Assert.AreEqual("pane", page.SearchText, "with the same search still running");
        await Until(window, () => page.SearchMatchCount == Surface(view).Found.Count && page.SearchMatchCount > 0,
                    "marked on the page it opened, once that page is laid out");
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("help-search-box")]
    public void CtrlF_PutsTheKeyboardInTheSearchBox_FromAnywhereInThePane() => HeadlessShell.RunAsync(async () =>
    {
        var page = Page(out _);
        var view = new HelpView(page);
        var window = Show(view);
        var box = Named<TextBox>(view, "Help_SearchBox");
        box.Text = "earlier";
        Surface(view).Focus();
        Settle(window);

        window.KeyPress(Key.F, RawInputModifiers.Control, PhysicalKey.F, "f");
        await Until(window, () => box.IsFocused, "Ctrl+F goes to the search box");
        Assert.AreEqual("earlier", box.SelectedText, "what is in it picked out to be typed over");
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("help-index-button")]
    public void TheIndexButton_ShowsEveryHelpPage_AndKeepsThePaneThere() => HeadlessShell.Run(() =>
    {
        var page = Page(out _);
        var view = new HelpView(page);
        var window = Show(view);

        var button = Named<Button>(view, "Help_IndexButton");
        button.Command!.Execute(button.CommandParameter);
        Settle(window);

        Assert.AreEqual(IHelpPages.IndexTopic, page.Topic);
        Assert.IsTrue(page.IsPinned, "the reader took it there, so it no longer follows the page beside it");
        view.Dispose();
    });

    [TestMethod]
    [CoversNode("help-document")]
    public void CtrlWheel_ZoomsThePagesText_AndAPlainWheelLeavesItBe() => HeadlessShell.Run(() =>
    {
        var page = Page(out _);
        var view = new HelpView(page);
        var window = Show(view);
        var over = new Point(450, 500);

        window.MouseWheel(over, new Vector(0, 1), RawInputModifiers.Control);
        Settle(window);
        Assert.AreEqual(110, page.Zoom.Percent, "Ctrl+wheel up zooms in a step");
        Assert.AreEqual(page.Zoom.FontSize, Surface(view).BaseFontSize, "and the page's text is drawn at the zoomed size");

        window.MouseWheel(over, new Vector(0, -1), RawInputModifiers.None);
        Settle(window);
        Assert.AreEqual(110, page.Zoom.Percent, "a plain wheel scrolls, and zooms nothing");

        Surface(view).Focus();
        window.KeyPress(Key.D0, RawInputModifiers.Control, PhysicalKey.Digit0, "0");
        Settle(window);
        Assert.AreEqual(100, page.Zoom.Percent, "Ctrl+0 puts it back");
        view.Dispose();
    });

    [TestMethod]
    public void ClosingThePage_LetsGoOfTheSurfaceItWasHanded() => HeadlessShell.Run(() =>
    {
        var page = Page(out var typing);
        var view = new HelpView(page);
        Show(view);

        view.Dispose();

        Assert.IsNull(page.FindInRendered, "the page no longer reaches into a surface that is gone");
        Assert.IsNull(page.StepRendered);
        Assert.IsNull(page.ClearRendered);
        Assert.IsTrue(typing.IsDisposed, "and a search waiting on a pause in typing never runs");
    });

    /// <summary>The pause in typing a search waits for, held until the test says it has come.</summary>
    private sealed class HeldPause(Action elapsed) : IUiTimer
    {
        public TimeSpan Interval { get; set; }

        public bool IsRunning { get; private set; }

        public bool IsDisposed { get; private set; }

        public void Start() => IsRunning = true;

        public void Stop() => IsRunning = false;

        public void Restart() => IsRunning = true;

        public void Dispose()
        {
            IsRunning  = false;
            IsDisposed = true;
        }

        /// <summary>Typing has paused: the search waiting on it runs.</summary>
        public void Pause()
        {
            if (!IsRunning) return;
            IsRunning = false;
            elapsed();
        }
    }

    /// <summary>Three help pages — the index, Text and Markdown — searched as the session's library searches them.</summary>
    private sealed class Pages : IHelpPages
    {
        private static readonly HelpTopic Index = new(IHelpPages.IndexTopic, "Nexaflow help", "Nexaflow.Shell/help/index.md");
        private static readonly HelpTopic Text = new("Text", "Text viewer", "Nexaflow.Features.Text/help/Text.md");
        private static readonly HelpTopic Markdown = new("Markdown", "Markdown", "Nexaflow.Features.Markdown/help/Markdown.md");

        private static readonly Dictionary<string, string> Sources = new(StringComparer.OrdinalIgnoreCase)
        {
            [IHelpPages.IndexTopic] = "# Nexaflow help\n\n- [Text viewer](help:Text)\n- [Markdown](help:Markdown)\n",
            ["Text"]     = "# Text viewer\n\nOpen any text file; the pane shows it with line numbers.\n\n## Searching\n\nType in the pane's search box.\n",
            ["Markdown"] = "# Markdown\n\nTables and diagrams render in the pane.\n",
        };

        public string Title => "Help";

        public IReadOnlyList<HelpTopic> Topics => [Markdown, Text];

        public event Action? Changed { add { } remove { } }

        public HelpTopic? Find(string? topic) => Topics.FirstOrDefault(t => string.Equals(t.Topic, topic, StringComparison.OrdinalIgnoreCase));

        public HelpDocument Load(string? topic) => Find(topic) is { } found
            ? new HelpDocument(found, Sources[found.Topic])
            : new HelpDocument(Index, Sources[IHelpPages.IndexTopic], topic);

        public string? Source(HelpTopic topic) => Sources.GetValueOrDefault(topic.Topic);

        public string AssistantContext(HelpDocument doc) => doc.Markdown;

        public Task EnsureIndexedAsync() => Task.CompletedTask;

        public IReadOnlyList<HelpSearchResult> Search(TextSearchMatcher matcher, string? excludeTopic) =>
            Topics.Where(t => !string.Equals(t.Topic, excludeTopic, StringComparison.OrdinalIgnoreCase))
                  .Select(t => new HelpSearchResult(t, matcher.Occurrences(Sources[t.Topic]).Count, Sources[t.Topic]))
                  .Where(r => r.MatchCount > 0)
                  .OrderByDescending(r => r.MatchCount)
                  .ToList();

        public IReadOnlyList<HelpHit> Hits(TextSearchMatcher matcher, string? currentTopic, int cap, out int total)
        {
            total = 0;
            return [];
        }

        public string? TopicFromLink(string? url) =>
            url is not null && url.StartsWith("help:", StringComparison.OrdinalIgnoreCase) ? url[5..].Split('#')[0] is { Length: > 0 } t ? t : IHelpPages.IndexTopic : null;

        public string? AnchorFromLink(string? url) => url?.Split('#') is [_, var anchor] ? anchor : null;

        public string? PictureName(HelpTopic page, string src) => null;

        public byte[]? ReadPicture(string name) => null;
    }
}
