using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.WindowsSearch;
using Nexaflow.Features.WindowsSearch.Services;
using Nexaflow.Features.WindowsSearch.ViewModels;
using Nexaflow.Features.WindowsSearch.Views;
using Nexaflow.Localization;
using Nexaflow.Search;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Windows Search results page as the Avalonia shell draws it, on the shell's own application and themes: the header names
/// the scope and holds the query in a box that edits it; the banner shows, for each phase of a search, only the question that
/// phase asks; a row wears its verification badge in the colour its state names, struck through once rejected; every column
/// sorts by a property of the row; the empty state shows only while nothing is listed and nothing is on its way; the action
/// strip follows the grid's selection; and a row opened from the grid is opened as the page opens a result.
/// <para>
/// No index is asked: the page is shown with no query, and rows are put on it as a search would.
/// </para>
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("win-search-ui")]
public class SearchViewTests
{
    private static readonly string[] BannerButtons =
        ["VerifyRemaining", "SkipVerification", "ScanFolder", "DeclineScan", "StopScan", "RescanFolder", "RunAsNewSearch", "DeclineNewSearch"];

    private static SearchViewModel Model(string root = @"C:\work", IReadOnlyList<string>? drives = null, IShellServices? shell = null) =>
        new(string.Empty, root, drives ?? [], shell ?? Substitute.For<IShellServices>());

    private static (SearchView View, Window Window) Show(SearchViewModel model)
    {
        var themes = new ThemeManager(Application.Current!);
        themes.Apply(ThemeOption.Dark);
        var view = new SearchView(model);
        var window = new Window { Width = 1100, Height = 500, Content = view };
        window.Show();
        Settle(window);
        return (view, window);
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static SearchResultEntry Row(string name, SearchHitState state = SearchHitState.Verified, long size = 1, string kind = "Text Document") => new()
    {
        FileName  = name,
        FilePath  = $@"C:\work\{name}",
        Directory = string.Empty,
        SizeBytes = size,
        Modified  = new DateTime(2026, 1, 1).AddDays(size),
        Kind      = kind,
        State     = state,
    };

    private static void List(SearchViewModel model, params SearchResultEntry[] rows)
    {
        foreach (var row in rows) model.Results.Add(row);
        model.ResultCount = model.Results.Count;
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static IBrush Token(Control view, string key) =>
        view.TryFindResource(key, view.ActualThemeVariant, out var found) && found is IBrush brush
            ? brush
            : throw new AssertFailedException($"the theme holds no brush '{key}'");

    private static TextBlock NameOf(Control view, string name) =>
        view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("name") && t.Text == name);

    private static Border BadgeOf(TextBlock name) =>
        ((Panel)((StackPanel)name.Parent!).Children[0]).Children.OfType<Border>().Single();

    [TestMethod]
    public void TheView_DrawsTheSearchPage() =>
        CollectionAssert.Contains(typeof(SearchView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(SearchViewModel));

    [TestMethod]
    [CoversNode("search-topbar")]
    public void TheHeader_NamesTheScope_AndTheQueryBoxEditsTheQuery() => HeadlessShell.Run(() =>
    {
        var model = Model(@"D:\src");
        var (view, window) = Show(model);

        CollectionAssert.IsSubsetOf(new[] { "SearchView", "SearchScope", "SearchQueryBox", "ResultList", "OpenResult", "OpenResultLocation", "SearchStatus" },
                                    Ids(view).ToArray());
        Assert.AreEqual(@"D:\src", Named<TextBlock>(view, "SearchScope").Text);
        Assert.AreEqual(Str.Get("WindowsSearch.Status.EnterTerm"), model.StatusText, "shown with no query, the page asks for one rather than searching");

        var box = Named<TextBox>(view, "SearchQueryBox");
        Assert.IsFalse(box.IsReadOnly, "the query is a field to edit, not a label");
        box.Text = "*.cs";
        Settle(window);
        Assert.AreEqual("*.cs", model.SearchQuery, "an edit reaches the model as it is typed, so Enter runs the query as it now reads");
        Assert.IsTrue(box.KeyBindings.Any(k => k.Command == model.RunSearchCommand), "Enter in the box runs the search");
        window.Close();

        var (thisPc, pcWindow) = Show(Model(root: string.Empty, drives: [@"C:\", @"D:\"]));
        Assert.AreEqual(Str.Get("WindowsSearch.Breadcrumb.ThisPc"), Named<TextBlock>(thisPc, "SearchScope").Text,
            "a search of every drive names This PC rather than leaving the scope blank");
        pcWindow.Close();
    });

    [TestMethod]
    [CoversNode("search-verify")]
    [CoversNode("win-search-folder-scan")]
    public void EachPhaseOfTheBanner_AsksOnlyItsOwnQuestion() => HeadlessShell.Run(() =>
    {
        var model = Model();
        var (view, window) = Show(model);

        Assert.IsFalse(Ids(view).Contains("VerificationBannerText"), "with nothing to report, there is no banner");

        var cases = new (VerifyPhase Phase, bool CanRescan, string[] Buttons)[]
        {
            (VerifyPhase.Prompt,         false, ["VerifyRemaining", "SkipVerification"]),
            (VerifyPhase.OfferScan,      false, ["ScanFolder", "DeclineScan"]),
            (VerifyPhase.Scanning,       false, ["StopScan"]),
            (VerifyPhase.OfferNewSearch, false, ["RunAsNewSearch", "DeclineNewSearch"]),
            (VerifyPhase.Running,        false, []),
            (VerifyPhase.Searching,      false, []),
            (VerifyPhase.Done,           false, []),
            (VerifyPhase.Done,           true,  ["RescanFolder"]),
        };
        foreach (var (phase, canRescan, buttons) in cases)
        {
            model.CanRescan          = canRescan;
            model.VerificationPhase  = phase;
            model.VerificationBanner = $"phase {phase}";
            Settle(window);

            var shown = Ids(view);
            Assert.IsTrue(shown.Contains("VerificationBannerText"), $"{phase} reports through the banner");
            Assert.AreEqual($"phase {phase}", Named<TextBlock>(view, "VerificationBannerText").Text);
            CollectionAssert.AreEquivalent(buttons, BannerButtons.Where(shown.Contains).ToArray(),
                $"{phase}{(canRescan ? " after a stopped scan" : "")} offers exactly its own answers");
        }

        model.VerificationPhase = VerifyPhase.None;
        Settle(window);
        Assert.IsFalse(Ids(view).Contains("VerificationBannerText"), "an answered question takes the banner with it");
        window.Close();
    });

    [TestMethod]
    [CoversNode("search-result-row")]
    [CoversNode("search-verify")]
    public void ARow_WearsTheBadgeItsStateNames_AndARejectedOneIsStruckThrough() => HeadlessShell.Run(() =>
    {
        var model = Model();
        var (view, window) = Show(model);
        var queued = Row("queued.txt", SearchHitState.Candidate, 2);
        List(model, Row("proven.txt"), queued, Row("probable.pdf", SearchHitState.Uncertain, 3),
             Row("unreadable.bin", SearchHitState.Unreadable, 4), Row("rejected.txt", SearchHitState.Rejected, 5));
        Settle(window);

        Assert.IsFalse(BadgeOf(NameOf(view, "proven.txt")).IsVisible, "a proven row carries no badge");
        foreach (var (name, brush, mark) in new[]
                 {
                     ("queued.txt", "TextMutedBrush", "?"), ("probable.pdf", "WarningBrush", "?"),
                     ("unreadable.bin", "TextMutedBrush", "?"), ("rejected.txt", "DangerBrush", "✕"),
                 })
        {
            var badge = BadgeOf(NameOf(view, name));
            Assert.IsTrue(badge.IsVisible, $"{name} carries a badge");
            Assert.AreSame(Token(view, brush), badge.Background, $"{name}'s badge is {brush}");
            Assert.AreEqual(mark, ((TextBlock)badge.Child!).Text);
            Assert.IsNotNull(ToolTip.GetTip(badge), $"{name}'s badge says what it means");
        }

        Assert.IsTrue(NameOf(view, "rejected.txt").TextDecorations?.Any(d => d.Location == TextDecorationLocation.Strikethrough) == true,
            "a rejected row is struck through");
        Assert.IsNull(NameOf(view, "proven.txt").TextDecorations);

        queued.State = SearchHitState.Verified;
        Settle(window);
        Assert.IsFalse(BadgeOf(NameOf(view, "queued.txt")).IsVisible, "a row settled in place loses its badge in place");
        window.Close();
    });

    [TestMethod]
    [CoversNode("search-column-sort")]
    public void EveryColumn_SortsByAPropertyOfTheRow_AndAHeaderTurnsTheRows() => HeadlessShell.Run(() =>
    {
        var model = Model();
        var (view, window) = Show(model);
        List(model, Row("b.txt", size: 20), Row("c.txt", size: 3), Row("a.txt", size: 100));
        Settle(window);

        var grid = Named<NexaGrid>(view, "ResultList");
        foreach (var column in grid.Columns)
        {
            Assert.IsNotNull(column.SortKey, $"{column.Header} sorts");
            Assert.IsNotNull(typeof(SearchResultEntry).GetProperty(column.SortKey!), $"{column.Header} sorts by '{column.SortKey}', a property of the row");
        }

        var size = grid.Columns.Single(c => AutomationProperties.GetAutomationId(c) == "Search_Column_Size");
        grid.Sort(size);
        Settle(window);
        CollectionAssert.AreEqual(new[] { "c.txt", "b.txt", "a.txt" }, grid.Rows.Cast<SearchResultEntry>().Select(r => r.FileName).ToArray(),
            "by size, smallest first — the bytes, not the text they are shown as");
        grid.Sort(size);
        Settle(window);
        CollectionAssert.AreEqual(new[] { "a.txt", "b.txt", "c.txt" }, grid.Rows.Cast<SearchResultEntry>().Select(r => r.FileName).ToArray(),
            "clicked again, the other way");
        window.Close();
    });

    [TestMethod]
    [CoversNode("search-results-list")]
    public void TheEmptyState_ShowsOnlyWhileNothingIsListedAndNothingIsOnItsWay() => HeadlessShell.Run(() =>
    {
        var model = Model();
        var (view, window) = Show(model);
        TextBlock Empty() => view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == Str.Get("WindowsSearch.Results.Empty"));

        Assert.IsTrue(Empty().IsEffectivelyVisible, "nothing listed, nothing running");
        Assert.IsFalse(Ids(view).Contains("SearchProgress"));

        model.IsSearching = true;
        Settle(window);
        Assert.IsFalse(Empty().IsEffectivelyVisible, "a search under way has not found nothing yet");
        Assert.IsTrue(Ids(view).Contains("SearchProgress"), "the bar runs while the search does");

        model.IsSearching = false;
        List(model, Row("found.txt"));
        Settle(window);
        Assert.IsFalse(Empty().IsEffectivelyVisible, "rows are listed");
        Assert.IsFalse(Ids(view).Contains("SearchProgress"));
        window.Close();
    });

    [TestMethod]
    [CoversNode("search-open-file")]
    [CoversNode("search-open-location")]
    public void TheActionStrip_FollowsTheGridsSelection_AndAnOpenedRowIsOpenedAsTheModelOpensAResult() => HeadlessShell.Run(() =>
    {
        var model = Model();
        var (view, window) = Show(model);
        var row = Row("notes.txt");
        List(model, row);
        Settle(window);

        var open = Named<Button>(view, "OpenResult");
        var location = Named<Button>(view, "OpenResultLocation");
        Assert.IsFalse(open.IsEffectivelyEnabled, "nothing is selected to open");
        Assert.IsFalse(location.IsEffectivelyEnabled);

        var grid = Named<NexaGrid>(view, "ResultList");
        grid.SelectedItem = row;
        Settle(window);
        Assert.AreSame(row, model.SelectedEntry, "the grid's selection is the model's");
        Assert.IsTrue(open.IsEffectivelyEnabled);
        Assert.IsTrue(location.IsEffectivelyEnabled);

        Assert.AreSame(model.OpenResultCommand, grid.RowActivatedCommand, "a row double-clicked or entered is opened as a result");
        window.Close();
    });

    [TestMethod]
    public void TheView_HardCodesNoColour()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(System.IO.Path.Combine(root.FullName, "Nexaflow.slnx"))) root = root.Parent;
        Assert.IsNotNull(root, "the repository root is above the test output");

        var xaml = File.ReadAllText(System.IO.Path.Combine(root.FullName, "src", "Nexaflow.Features", "Nexaflow.Features.WindowsSearch", "Views", "SearchView.axaml"));
        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(xaml, @"=""#[0-9A-Fa-f]{6,8}"""),
            "the search page must not hard-code a colour — see docs/theming.md");
    }
}
