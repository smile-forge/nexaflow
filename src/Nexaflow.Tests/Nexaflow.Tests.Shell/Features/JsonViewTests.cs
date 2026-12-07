using System.Reflection;
using System.Text;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Json.Models;
using Nexaflow.Features.Json.Services;
using Nexaflow.Features.Json.ViewModels;
using Nexaflow.Features.Json.Views;
using Nexaflow.IO.Common;
using Nexaflow.Search;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Text.Surface;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The JSON page as the Avalonia shell draws it, on the shell's own application and themes: the file is read the first time the page is
/// shown, every control its journey names carries its AutomationId, a node's text opens in an editor whose writing is taken in when it
/// lets go of the keyboard, a nested array tables beneath its row and the root array in a grid in the list's place, a "?" search washes
/// the rows it found, the keys open, close and move rows, and closing the page lets go of the table.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("json-ui")]
public class JsonViewTests
{
    private const string Nested = """
        { "company": "Smile Forge", "teams": [ { "name": "Platform", "size": 2 }, { "name": "AI", "lead": true } ], "meta": { "founded": 2021 } }
        """;

    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("jsonview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    private string Sample(string content = Nested)
    {
        var path = Path.Combine(_folder, "sample.json");
        File.WriteAllText(path, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return path;
    }

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        shell.RunOnUiAsync(Arg.Any<Func<Task<bool>>>()).Returns(call => call.Arg<Func<Task<bool>>>()());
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
        Dispatcher.UIThread.RunJobs();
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
    private static async Task<(JsonViewModel Page, JsonView View, Window Window)> OpenAsync(string path)
    {
        var page = new JsonViewModel(path, VirtualFileSystem.Instance, new JsonPathEvaluator(), Shell());
        var view = new JsonView(page);
        var window = Show(view);
        // The read is real file IO, off the UI thread: waited for by the clock, not by turns of the dispatcher.
        for (var waited = 0; waited < 100 && (page.Root is null || page.IsLoading); waited++)
        {
            await Task.Delay(50);
            Settle(window);
        }
        Assert.IsNotNull(page.Root, "showing the page reads the file");
        Settle(window);
        return (page, view, window);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    /// <summary>A toggle pressed as UI Automation presses it — what a click and a journey both do.</summary>
    private static void Press(ToggleButton toggle) => ((IToggleProvider)ControlAutomationPeer.CreatePeerForElement(toggle)).Toggle();

    private static void Select(JsonViewModel page, Window window, string key)
    {
        page.SelectedDisplayItem = page.DisplayItems.OfType<JsonTreeDisplayItem>().First(i => i.Node.Key == key);
        Settle(window);
    }

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(JsonView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(JsonViewModel));

    [TestMethod]
    public void ShowingThePage_ReadsTheFileOnce_AndDrawsEveryControlItsJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());

        var ids = Ids(view);
        foreach (var id in new[] { "JsonView", "Json_TreeMode", "Json_TextMode", "Json_TableMode", "Json_Format", "Json_DisplayList", "Json_RowExpand" })
            Assert.IsTrue(ids.Contains(id), $"{id} is drawn");
        Assert.IsFalse(ids.Contains("Json_Save"), "Save waits until something changed");
        Assert.IsFalse(ids.Contains("Json_RootTable"), "the tree is shown, not the table");

        var root = page.Root;
        window.Content = null;
        Settle(window);
        window.Content = view;
        Settle(window);
        Assert.AreSame(root, page.Root, "coming back to the page does not read the file again");

        page.FormatJsonCommand.Execute(null);
        Settle(window);
        ids = Ids(view);
        Assert.IsTrue(ids.Contains("Json_Save") && ids.Contains("Json_Modified"), "a change shows Save and the status bar's flag");
        window.Close();
    });

    [TestMethod]
    [CoversNode("json-text-mode")]
    public void TextMode_OpensTheNodesJsonInAnEditor_AndWhatIsWrittenIsTakenInWhenItLetsGo() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());
        Select(page, window, "meta");

        Press(Named<ToggleButton>(view, "Json_TextMode"));
        Settle(window);

        Assert.IsTrue(page.IsTextModeActive, "pressing the toggle opens the node's text");
        var editor = Named<NexaTextSurface>(view, "Json_InlineEditor");
        StringAssert.Contains(editor.Document!.ToString(), "founded");

        editor.Focus();
        window.KeyTextInput(" ");
        Settle(window);
        Assert.IsTrue(editor.IsKeyboardFocusWithin, "the editor has the keyboard");
        Assert.IsTrue(editor.Document.IsDirty, "what is typed is written in the node's text");
        Assert.IsFalse(page.IsModified, "nothing is taken in while the editor has the keyboard");

        Named<ListBox>(view, "Json_DisplayList").ContainerFromIndex(0)!.Focus();
        Settle(window);
        Assert.IsTrue(page.IsModified, "letting go of the keyboard takes in what was written");
        window.Close();
    });

    [TestMethod]
    [CoversNode("json-table-mode")]
    public void TableMode_OnANestedArray_DrawsAGridBeneathItsRow_WithAColumnPerKey() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());
        Select(page, window, "teams");

        Press(Named<ToggleButton>(view, "Json_TableMode"));
        Settle(window);
        await Until(window, () => Ids(view).Contains("Json_InlineTable"), "the table opens beneath the row");

        var grid = Named<NexaGrid>(view, "Json_InlineTable");
        CollectionAssert.AreEqual(new[] { "name", "size", "lead" }, grid.Columns.Select(c => c.Header).ToArray());
        Assert.AreEqual(2, grid.RowCount);
        Assert.AreEqual("\"Platform\"", grid.Columns[0].TextOf(grid.ItemAt(0)), "a cell reads the item's value under its key");
        Assert.IsTrue(grid.Columns.All(c => c.IsSortable), "a nested table sorts by any column");
        window.Close();
    });

    [TestMethod]
    [CoversNode("json-table-mode")]
    public void TheRootArrayTabled_IsAGridInTheListsPlace_UntilTheTreeIsChosenAgain() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample("""[ { "id": 1, "name": "Alice" }, { "id": 2, "name": "Bob" } ]"""));
        page.SelectedDisplayItem = page.DisplayItems[0];
        Settle(window);

        Press(Named<ToggleButton>(view, "Json_TableMode"));
        Settle(window);

        var ids = Ids(view);
        Assert.IsTrue(ids.Contains("Json_RootTable"));
        Assert.IsFalse(ids.Contains("Json_DisplayList"), "the grid takes the list's place");
        var grid = Named<NexaGrid>(view, "Json_RootTable");
        CollectionAssert.AreEqual(new[] { "id", "name" }, grid.Columns.Select(c => c.Header).ToArray());
        Assert.AreEqual(2, grid.RowCount);
        Assert.IsFalse(grid.Columns.Any(c => c.IsSortable), "a streamed table keeps the file's order");

        grid.SelectedItem = grid.ItemAt(1);
        Settle(window);
        Assert.AreEqual("$[1]", page.SelectedNode?.GetJsonPath(), "a row picked in the grid is the page's selection");

        Press(Named<ToggleButton>(view, "Json_TreeMode"));
        Settle(window);
        ids = Ids(view);
        Assert.IsTrue(ids.Contains("Json_DisplayList") && !ids.Contains("Json_RootTable"), "Tree brings the list back");
        window.Close();
    });

    [TestMethod]
    [CoversNode("json-search")]
    public void ARowASearchFound_IsWashed() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());

        await page.SearchAsync(SearchSyntax.ParseRequest("Platform"), display: true, default);
        Settle(window);

        var rows = Named<ListBox>(view, "Json_DisplayList").GetRealizedContainers().OfType<ListBoxItem>().ToList();
        var teams = rows.Single(r => r.DataContext is JsonTreeDisplayItem { Node.Key: "teams" });
        var company = rows.Single(r => r.DataContext is JsonTreeDisplayItem { Node.Key: "company" });
        Assert.IsTrue(teams.TryFindResource("Search.RowWash", teams.ActualThemeVariant, out var wash));
        Assert.AreSame(wash, teams.Background, "the item holding the match is washed");
        Assert.AreNotSame(wash, company.Background, "the rest are not");
        window.Close();
    });

    [TestMethod]
    [CoversNode("json-expand-collapse")]
    public void RightAndLeft_OpenAndCloseTheSelectedRow_AndAltUpMovesIt() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample());
        Select(page, window, "meta");
        var list = Named<ListBox>(view, "Json_DisplayList");
        list.ContainerFromItem(page.SelectedDisplayItem!)!.Focus();
        Settle(window);

        window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        Settle(window);
        Assert.IsTrue(((JsonTreeDisplayItem)page.SelectedDisplayItem!).IsExpanded, "Right opens the selected row");

        window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
        Settle(window);
        Assert.IsFalse(((JsonTreeDisplayItem)page.SelectedDisplayItem!).IsExpanded, "Left closes it");

        window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Settle(window);
        CollectionAssert.AreEqual(new[] { "company", "meta", "teams" },
            ((JsonObjectNodeModel)page.Root!).Children.Select(c => c.Key).ToArray(), "Alt+Up moves it before its sibling");
        Assert.AreEqual("meta", page.SelectedNode?.Key, "and it stays selected");
        window.Close();
    });

    [TestMethod]
    public void ClosingThePage_LetsGoOfTheTable() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync(Sample("""[ { "id": 1 } ]"""));
        page.SelectedDisplayItem = page.DisplayItems[0];
        page.SetTableModeCommand.Execute(null);
        Assert.IsNotNull(page.RootTable);

        view.Dispose();

        Assert.IsNull(page.RootTable, "the table stops following the list");
        window.Close();
    });
}
