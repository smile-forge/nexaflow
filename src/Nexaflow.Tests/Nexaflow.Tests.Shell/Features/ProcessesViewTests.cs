using System.ComponentModel;
using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Processes.Models;
using Nexaflow.Features.Processes.Services;
using Nexaflow.Features.Processes.ViewModels;
using Nexaflow.Features.Processes.Views;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

using KeyModifiers = Avalonia.Input.KeyModifiers;
using Nexaflow.Session;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The process list and a process's details as the Avalonia shell draws them, on the shell's own application and themes: every
/// control the journey names carries its AutomationId, a header click sorts through the page — whose chevron the column then
/// shows — the tree's keys open, close and walk a branch and Delete asks before killing, a busy process's CPU is coloured by its
/// load, the detail page's sections are named by their tags and its priority picker shows the live class in words, a Modules
/// header sorts through the page, and closing a page stops its sampling.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("processes-ui")]
public class ProcessesViewTests
{
    /// <summary>The system as these tests have it: a parent with two children, one busy and one idle, and a heavy root.</summary>
    private static ProcessSnapshot Snapshot() => new()
    {
        Processes =
        [
            new ProcessSample { Pid = 10, ParentPid = 0,  Name = "parent.exe", CpuPercent = 1 },
            new ProcessSample { Pid = 11, ParentPid = 10, Name = "busy.exe",   CpuPercent = 20 },
            new ProcessSample { Pid = 12, ParentPid = 10, Name = "idle.exe",   CpuPercent = 0 },
            new ProcessSample { Pid = 20, ParentPid = 0,  Name = "heavy.exe",  CpuPercent = 70, WorkingSet = 4_000_000 },
        ],
        SystemCpuPercent  = 30,
        MemoryLoadPercent = 50,
    };

    private static ProcessDetail Detail() => new()
    {
        Pid = 20, Name = "heavy.exe", Path = @"C:\Tools\heavy.exe", PriorityClass = "High",
        Threads = [new ThreadInfo { Tid = 1 }, new ThreadInfo { Tid = 2 }],
        Modules =
        [
            new ModuleInfo { Name = "b.dll", Path = @"C:\b.dll", Size = 2 },
            new ModuleInfo { Name = "a.dll", Path = @"C:\a.dll", Size = 9 },
        ],
    };

    private sealed class Source : IProcessSource
    {
        public ProcessSnapshot Snapshot() => ProcessesViewTests.Snapshot();
        public ProcessDetail? ReadDetail(int pid) => pid == 20 ? Detail() : null;
    }

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.ConfirmAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(false));
        return shell;
    }

    private static Window Show(Control view, ThemeOption theme = ThemeOption.Dark)
    {
        new ThemeManager(Application.Current!).Apply(theme);
        var window = new Window { Width = 1300, Height = 800, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        for (var i = 0; i < 3; i++)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static (ProcessesViewModel Page, ProcessesView View, Window Window, IShellServices Shell) OpenList()
    {
        var shell  = Shell();
        var page   = new ProcessesViewModel(shell, new Source());
        page.ApplySnapshot(Snapshot());
        var view   = new ProcessesView(page);
        var window = Show(view);
        return (page, view, window, shell);
    }

    private static (ProcessDetailViewModel Page, ProcessDetailView View, Window Window) OpenDetail()
    {
        var page   = new ProcessDetailViewModel(Shell(), 20, new Source());
        page.ApplyDetail(Detail());
        var view   = new ProcessDetailView(page);
        var window = Show(view);
        return (page, view, window);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static void Key(Control target, Key key) =>
        target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = KeyModifiers.None, Source = target });

    [TestMethod]
    public void TheViews_DrawTheirPages()
    {
        CollectionAssert.Contains(typeof(ProcessesView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(ProcessesViewModel));
        CollectionAssert.Contains(typeof(ProcessDetailView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(ProcessDetailViewModel));
    }

    [TestMethod]
    public void TheList_DrawsEveryIdTheJourneyNames() => HeadlessShell.Run(() =>
    {
        var (_, view, window, _) = OpenList();

        var drawn = Ids(view);
        foreach (var id in new[] { "ProcessesView", "ProcList", "Proc_Search", "Proc_ToggleTree", "Proc_ExpandAll", "Proc_CollapseAll",
                                   "Proc_ToggleLive", "Proc_Refresh", "Proc_RowExpand" })
            Assert.IsTrue(drawn.Contains(id), $"{id} is drawn");
        window.Close();
    });

    [TestMethod]
    public void TheDetails_DrawEveryIdTheJourneyNames() => HeadlessShell.Run(() =>
    {
        var (_, view, window) = OpenDetail();

        var drawn = Ids(view);
        foreach (var id in new[] { "ProcessDetailView", "ProcessDetail_ToggleLive", "ProcessDetail_Refresh", "ProcessDetail_Kill",
                                   "ProcessDetail_Sections", "ProcessDetail_CopyPath", "ProcessDetail_CopyCommandLine",
                                   "ProcessDetail_OpenLocation", "ProcessDetail_Priority" })
            Assert.IsTrue(drawn.Contains(id), $"{id} is drawn");
        window.Close();
    });

    [TestMethod]
    [CoversNode("process-columns")]
    public void AHeaderClick_SortsThroughThePage_AndItsColumnShowsTheWay() => HeadlessShell.Run(() =>
    {
        var (page, view, window, _) = OpenList();
        var grid = Named<NexaGrid>(view, "ProcList");
        var name = grid.Columns.Single(c => c.SortKey == "Name");
        var cpu  = grid.Columns.Single(c => c.SortKey == "CpuPercent");
        Assert.AreEqual(ListSortDirection.Descending, cpu.SortDirection, "the page opens busiest first, and CPU says so");

        grid.Sort(name);
        Settle(window);

        Assert.AreEqual("Name", page.SortColumn, "the page took the click");
        Assert.AreEqual(ListSortDirection.Ascending, name.SortDirection, "names run A to Z");
        Assert.IsNull(cpu.SortDirection, "and CPU is no longer the sorted column");
        CollectionAssert.AreEqual(new[] { "heavy.exe", "parent.exe" }, page.Rows.Select(r => r.Name).ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("processes-keyboard")]
    public void TheTreesKeys_OpenCloseAndWalkABranch_AndDeleteAsksFirst() => HeadlessShell.Run(() =>
    {
        var (page, view, window, shell) = OpenList();
        var grid = Named<NexaGrid>(view, "ProcList");
        var parent = page.Rows.Single(r => r.Name == "parent.exe");
        page.SelectedRow = parent;
        Settle(window);

        Key(grid, Avalonia.Input.Key.Right);
        Assert.IsTrue(parent.IsExpanded, "Right opens the branch");
        Assert.AreEqual(4, page.Rows.Count);

        Key(grid, Avalonia.Input.Key.Right);
        Assert.AreEqual(1, page.SelectedRow?.Depth, "Right again steps into it");

        Key(grid, Avalonia.Input.Key.Left);
        Assert.AreSame(parent, page.SelectedRow, "Left from a child steps out to its parent");

        Key(grid, Avalonia.Input.Key.Left);
        Assert.IsFalse(parent.IsExpanded, "Left again closes the branch");
        Assert.AreEqual(2, page.Rows.Count);

        Key(grid, Avalonia.Input.Key.Delete);
        shell.Received(1).ConfirmAsync(Arg.Is<string>(t => t.Contains("parent.exe")), Arg.Any<string>(), Arg.Any<CancellationToken>());
        window.Close();
    });

    [TestMethod]
    [CoversNode("process-columns")]
    public void ACpuFigure_IsColouredByItsLoad() => HeadlessShell.Run(() =>
    {
        var (page, view, window, _) = OpenList();
        page.ExpandAllCommand.Execute(null);
        Settle(window);

        TextBlock CpuOf(string text) => view.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.Classes.Contains("number") && t.Text == text);

        Assert.IsTrue(CpuOf("70.0").Classes.Contains("heavy"), "half the machine or more is heavy");
        Assert.IsTrue(CpuOf("20.0").Classes.Contains("busy"), "15% or more is busy");
        Assert.IsFalse(CpuOf("1.0").Classes.Contains("busy") || CpuOf("1.0").Classes.Contains("heavy"), "a quiet process is neither");
        window.Close();
    });

    [TestMethod]
    [CoversNode("set-priority")]
    public void TheSections_AreNamedByTheirTags_AndThePriorityPickerShowsTheLiveClassInWords() => HeadlessShell.Run(() =>
    {
        var (page, view, window) = OpenDetail();

        var tabs = Named<VerticalTabControl>(view, "ProcessDetail_Sections");
        tabs.SelectedIndex = 3;
        Settle(window);
        Assert.AreEqual("Modules", page.SelectedSection, "a section is the page's by its tag, not its place");

        tabs.SelectedIndex = 0;
        Settle(window);
        var priority = Named<ComboBox>(view, "ProcessDetail_Priority");
        Assert.AreEqual("High", priority.SelectedValue, "the picker holds the live class");
        Assert.AreEqual(PriorityChoice.LabelOf("High"), (priority.SelectedItem as PriorityChoice)?.Label, "shown in the user's words");
        window.Close();
    });

    [TestMethod]
    [CoversNode("modules")]
    public void AModulesHeaderClick_SortsThroughThePage() => HeadlessShell.Run(() =>
    {
        var (page, view, window) = OpenDetail();
        Named<VerticalTabControl>(view, "ProcessDetail_Sections").SelectedIndex = 3;
        Settle(window);

        var grid = Named<NexaGrid>(view, "ProcessDetail_Modules");
        CollectionAssert.AreEqual(new[] { "a.dll", "b.dll" }, grid.Rows.OfType<ModuleInfo>().Select(m => m.Name).ToArray());

        grid.Sort(grid.Columns.Single(c => c.SortKey == "Size"));
        Settle(window);

        Assert.AreEqual("Size", page.ModuleSortColumn);
        CollectionAssert.AreEqual(new[] { "b.dll", "a.dll" }, grid.Rows.OfType<ModuleInfo>().Select(m => m.Name).ToArray(),
                                  "smallest first");
        Assert.AreEqual(ListSortDirection.Ascending, grid.Columns.Single(c => c.SortKey == "Size").SortDirection);
        window.Close();
    });

    [TestMethod]
    public void ClosingThePage_StopsItsSampling() => HeadlessShell.Run(() =>
    {
        var shell = Shell();
        var timer = Substitute.For<IUiTimer>();
        shell.CreateUiTimer(Arg.Any<TimeSpan>(), Arg.Any<Action>()).Returns(timer);
        var page = new ProcessesViewModel(shell, new Source());
        var view = new ProcessesView(page);
        var window = Show(view);
        timer.Received().Start();

        window.Content = null;
        Settle(window);
        timer.Received().Stop();

        view.Dispose();
        timer.Received().Dispose();
        window.Close();
    });

    [TestMethod]
    public void TheViews_HardCodeNoColour()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(System.IO.Path.Combine(root.FullName, "src", "Nexaflow.Features"))) root = root.Parent;
        Assert.IsNotNull(root, "the repository root is above the test output");

        var views = System.IO.Path.Combine(root.FullName, "src", "Nexaflow.Features", "Nexaflow.Features.Processes", "Views");
        foreach (var file in Directory.GetFiles(views, "*.axaml"))
            Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(file), @"=""#[0-9A-Fa-f]{6,8}"""),
                $"{System.IO.Path.GetFileName(file)} must not hard-code a colour — see docs/theming.md");
    }
}
