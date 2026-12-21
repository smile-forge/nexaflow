using System.IO;
using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Controls;
using Nexaflow.Features.Projects.Model;

using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Features.Projects.Views;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;
using Microsoft.Extensions.Logging;
using Nexaflow.Session.Services.Logging;
using Nexaflow.Shell.Services;
using Nexaflow.Localization;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Projects pages as the Avalonia shell draws them, on the shell's own application and themes: the list page's bucket
/// tabs switch what it lists and which actions it offers, a row opens on a double-click or Enter, the detail tab's editor
/// follows the selected item and offers Save only while there are edits to keep, the backlog board is dragged to reorder,
/// the AI summary's ··· shows only while the summary does not fit, and every control a journey names carries its
/// AutomationId. The projects are real folders under a test's temp directory.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("projects-ui")]
public class ProjectsViewTests
{
    private string _root = string.Empty;

    [TestInitialize]
    public void Setup() => _root = TestTemp.CreateSubdirectory("projects-view-").FullName;

    [TestCleanup]
    public void Teardown()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private ProjectsConfig Config()
    {
        var config = new ProjectsConfig
        {
            EnableProjects   = true,
            ProjectDirectory = Path.Combine(_root, "active"),
            ShelfDirectory   = Path.Combine(_root, "shelf"),
            ArchiveDirectory = Path.Combine(_root, "archive"),
        };
        Directory.CreateDirectory(config.ProjectDirectory);
        Directory.CreateDirectory(config.ShelfDirectory);
        Directory.CreateDirectory(config.ArchiveDirectory);
        return config;
    }

    private static ProjectOperations Seed(ProjectsConfig config, string folder, params string[] items)
    {
        Directory.CreateDirectory(Path.Combine(config.ProjectDirectory, folder));
        var ops = new ProjectOperations(config, config.ProjectDirectory);
        ops.ModifyProjectHeader(folder, folder.ToUpperInvariant(), "What the project is about.");
        foreach (var item in items) ops.AddToDo(folder, item, "Its detail.");
        return ops;
    }

    private static Window Show(Control view, double width = 1400, double height = 800)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = width, Height = height, Content = view };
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

    private static T Named<T>(Window window, string automationId) where T : Control =>
        ((Control)window.Content!).GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Window window) =>
        ((Control)window.Content!).GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static List<string?> Texts(Window window) =>
        ((Control)window.Content!).GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

    /// <summary>What the warning strips the page shows say.</summary>
    private static List<string?> Warnings(Window window)
    {
        Assert.IsTrue(window.TryFindResource("WarningBrush", window.ActualThemeVariant, out var warning));
        return ((Control)window.Content!).GetVisualDescendants().OfType<Border>()
            .Where(border => border.IsEffectivelyVisible && ReferenceEquals(border.Background, warning))
            .Select(border => border.GetVisualDescendants().OfType<TextBlock>().First().Text).ToList();
    }

    [TestMethod]
    public void EachView_DrawsItsModel()
    {
        static Type[] Drawn(Type view) => [.. view.GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType)];

        CollectionAssert.Contains(Drawn(typeof(ProjectsView)), typeof(ProjectsViewModel));
        CollectionAssert.Contains(Drawn(typeof(ProjectDetailView)), typeof(ProjectDetailViewModel));
        CollectionAssert.Contains(Drawn(typeof(BacklogStatusViewletView)), typeof(BacklogStatusViewletViewModel));
        CollectionAssert.Contains(Drawn(typeof(AiSummaryViewletView)), typeof(AiSummaryViewletViewModel));
        CollectionAssert.Contains(Drawn(typeof(ProjectsConfigEditorControl)), typeof(ProjectsConfig));
    }

    [TestMethod]
    [CoversNode("projects-list")]
    [CoversNode("projects-buckets-tabs")]
    public void TheList_SwitchesBucket_AndOffersWhatTheBucketAllows() => HeadlessShell.Run(() =>
    {
        var config = Config();
        Seed(config, "alpha");
        Directory.CreateDirectory(Path.Combine(config.ShelfDirectory, "gamma"));
        var page = new ProjectsViewModel(config);
        var window = Show(new ProjectsView(page));

        CollectionAssert.IsSubsetOf(
            new[] { "ProjectsView", "Projects_List", "Projects_BucketProjects", "Projects_BucketShelf", "Projects_BucketArchive",
                    "Projects_Refresh", "Projects_OpenProject", "Projects_OpenFiles", "Projects_Archive", "Projects_Shelf" },
            Ids(window).ToArray());
        Assert.IsFalse(Ids(window).Contains("Projects_Reactivate"), "an active project is not reactivated");

        // Pressed as a mouse presses it, the way a journey does: a tab that only answered to IsChecked being set would
        // pass a test that set it and fail the user.
        var shelf = Named<TabStripItem>(window, "Projects_BucketShelf");
        var centre = shelf.TranslatePoint(new Point(shelf.Bounds.Width / 2, shelf.Bounds.Height / 2), window)!.Value;
        window.MouseMove(centre);
        window.MouseDown(centre, MouseButton.Left);
        window.MouseUp(centre, MouseButton.Left);
        Settle(window);

        Assert.AreEqual(ProjectBucket.Shelf, page.SelectedBucket);
        Assert.AreEqual("gamma", page.SelectedProject?.DisplayName);
        Assert.IsTrue(Ids(window).Contains("Projects_Reactivate"));
        Assert.IsFalse(Ids(window).Contains("Projects_Archive"));
        window.Close();
    });

    [TestMethod]
    [CoversNode("projects-open")]
    public void ARow_OpensOnADoubleClickOrEnter() => HeadlessShell.Run(() =>
    {
        var config = Config();
        Seed(config, "alpha");
        var page = new ProjectsViewModel(config);
        var window = Show(new ProjectsView(page));

        Assert.AreSame(page.OpenProjectCommand, ListActivation.GetCommand(Named<ListBox>(window, "Projects_List")));
        window.Close();
    });

    [TestMethod]
    public void TheDisabledFeature_SaysSo_InPlaceOfTheList() => HeadlessShell.Run(() =>
    {
        var config = Config();
        config.EnableProjects = false;
        var window = Show(new ProjectsView(new ProjectsViewModel(config)));

        Assert.IsTrue(Ids(window).Contains("Projects_DisabledPlaceholder"));
        Assert.IsFalse(Ids(window).Contains("Projects_List"));
        window.Close();
    });

    [TestMethod]
    [CoversNode("projects-detail")]
    [CoversNode("projects-backlog-editor")]
    [CoversNode("projects-backlog-owner")]
    public void TheDetailTab_EditsTheSelectedItem_OfferingSaveOnlyForEditsNotYetSaved() => HeadlessShell.Run(() =>
    {
        var config = Config();
        var ops = Seed(config, "alpha", "First task", "Second task");
        var page = new ProjectDetailViewModel(ops, config, "alpha");
        var window = Show(new ProjectDetailView(page));

        page.SelectedTabIndex = ProjectDetailViewModel.BacklogTab;
        Settle(window);
        CollectionAssert.IsSubsetOf(
            new[] { "ProjectDetailView", "Projects_Tab_Overview", "Projects_Tab_Details", "Projects_Tab_Backlog", "Projects_Detail_NewTodoTitle",
                    "Projects_Detail_AddTodo", "Projects_Detail_Backlog", "Projects_Detail_RowProgress" },
            Ids(window).ToArray());

        page.SelectedItem = page.Backlog[0];
        Settle(window);
        CollectionAssert.IsSubsetOf(
            new[] { "Projects_Detail_StatusCombo", "Projects_Detail_Progress", "Projects_Detail_TaskToAi", "Projects_Detail_PlanWithAi",
                    "Projects_Detail_SaveItem", "Projects_Detail_DeleteTodo", "Projects_Detail_Assignee", "Projects_Detail_WaitingOn" },
            Ids(window).ToArray());

        var save = Named<Button>(window, "Projects_Detail_SaveItem");
        Assert.IsFalse(save.IsEffectivelyEnabled, "nothing to save yet");

        page.SelectedItem.Title = "First task, renamed";
        Settle(window);
        Assert.IsTrue(save.IsEffectivelyEnabled);

        var combo = Named<ComboBox>(window, "Projects_Detail_StatusCombo");
        Assert.AreEqual("NotStarted", (combo.SelectedItem as BacklogStatusDef)?.Key, "the dropdown shows the item's status");

        Named<ComboBox>(window, "Projects_Detail_Assignee").SelectedItem = BacklogAssignee.Agent;
        Named<TextBox>(window, "Projects_Detail_WaitingOn").Text = "the client";
        Settle(window);
        var saved = ops.GetToDo("alpha", page.SelectedItem.Id)!;
        Assert.AreEqual(BacklogAssignee.Agent, saved.Assignee, "saved as it is chosen");
        Assert.AreEqual("", saved.WaitingOn, "saved with Save");
        Assert.AreEqual("First task, renamed", page.SelectedItem.Title, "an edit not saved is kept");
        page.SaveItemCommand.Execute(null);
        Settle(window);
        Assert.AreEqual("the client", ops.GetToDo("alpha", page.SelectedItem.Id)!.WaitingOn);
        CollectionAssert.Contains(Texts(window), ProjectWords.RowNote(BacklogAssignee.Agent, "the client"), "the row says both");
        window.Close();
    });

    [TestMethod]
    [CoversNode("projects-overview-items")]
    public void TheOverview_IsWhatAProjectOpensOn_AndItsRowsShowTheItemInTheBacklog() => HeadlessShell.Run(() =>
    {
        var config = Config();
        var ops = Seed(config, "alpha", "First task", "Second task");
        var second = ops.GetProjectInfo("alpha").Backlog[1].Id;
        ops.ProgressToDo("alpha", second);
        var page = new ProjectDetailViewModel(ops, config, "alpha");
        var window = Show(new ProjectDetailView(page));

        Assert.AreEqual(ProjectDetailViewModel.OverviewTab, page.SelectedTabIndex);
        CollectionAssert.Contains(Texts(window), Str.Format("Projects.Change.AddedFormat", "First task"));
        CollectionAssert.Contains(Texts(window), Str.Get("Projects.Overview.NothingWaiting"));

        Named<Button>(window, "Projects_Overview_OpenItem").Command!.Execute(page.Overview.UnderWay.Single());
        Settle(window);
        Assert.AreEqual(ProjectDetailViewModel.BacklogTab, page.SelectedTabIndex);
        Assert.AreEqual(second, page.SelectedItem?.Id);
        Assert.AreEqual("AwaitingDesign", (Named<ComboBox>(window, "Projects_Detail_StatusCombo").SelectedItem as BacklogStatusDef)?.Key);
        page.SelectedItem = page.Backlog[0];
        Settle(window);
        page.SelectedItem = null;
        Settle(window);
        Assert.AreEqual(1, ops.GetActivity("alpha").Count(entry => entry.Kind == ProjectChangeKind.ItemStatusSet), "looking at an item sets no status");
        window.Close();
    });

    [TestMethod]
    [CoversNode("projects-backlog-reorder")]
    public void TheBacklogBoard_IsReorderedByDragging() => HeadlessShell.Run(() =>
    {
        var config = Config();
        var ops = Seed(config, "alpha", "First task", "Second task");
        var page = new ProjectDetailViewModel(ops, config, "alpha") { SelectedTabIndex = ProjectDetailViewModel.BacklogTab };
        var window = Show(new ProjectDetailView(page));

        Assert.AreSame(page.MoveBacklogItemCommand, DragReorder.GetCommand(Named<ListBox>(window, "Projects_Detail_Backlog")));
        window.Close();
    });

    [TestMethod]
    [CoversNode("projects-backlog-viewlet")]
    public void TheBacklogBar_CountsEachStatus_AndOffersTheWayIn() => HeadlessShell.Run(() =>
    {
        var config = Config();
        Seed(config, "alpha", "First task", "Second task");
        var bar = new BacklogStatusViewletViewModel(config, Substitute.For<IShellServices>(), Path.Combine(config.ProjectDirectory, "alpha"));
        var window = Show(new BacklogStatusViewletView(bar), width: 600, height: 40);

        Assert.AreEqual(2, bar.Tallies.Single().Count);
        CollectionAssert.IsSubsetOf(new[] { "Projects_BacklogViewlet", "Projects_BacklogViewlet_OpenProject" }, Ids(window).ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("projects-ai-summary-viewlet")]
    public void TheSummary_OffersToExpand_OnlyWhileItDoesNotFit() => HeadlessShell.Run(() =>
    {
        var ops = new ProjectOperations(Config());
        ops.WriteDirectorySummary(_root, string.Join("\n", Enumerable.Range(1, 30).Select(i => $"Summary line {i}.")));
        var controller = Substitute.For<IViewletController>();
        controller.CurrentMode.Returns(ViewletDisplayMode.DoubleBar);
        var summary = new AiSummaryViewletViewModel(ops, _root, controller);
        var window = Show(new AiSummaryViewletView(summary), width: 600, height: 70);

        Assert.IsTrue(Ids(window).Contains("Projects_AiSummaryOverflow"), "thirty lines do not fit two bars");
        Assert.IsTrue(Ids(window).Contains("Projects_AiSummaryEdit"));

        summary.EditCommand.Execute(null);
        Settle(window);
        Assert.IsFalse(Ids(window).Contains("Projects_AiSummaryOverflow"), "while writing there is nothing to expand");
        CollectionAssert.IsSubsetOf(new[] { "Projects_AiSummarySave", "Projects_AiSummaryText" }, Ids(window).ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("projects-config")]
    public void TheSettingsPage_CarriesTheIdsItsJourneysName() => HeadlessShell.Run(() =>
    {
        var config = Config();
        var window = Show(new ProjectsConfigEditorControl(config));

        CollectionAssert.IsSubsetOf(
            new[] { "ProjectsConfig_Enable", "ProjectDirectoryBox", "ProjectsConfig_BrowseProject", "ProjectsConfig_BrowseShelf",
                    "ProjectsConfig_BrowseArchive", "ProjectsConfig_AddStatus", "ProjectsConfig_MoveUp", "ProjectsConfig_MoveDown",
                    "ProjectsConfig_RemoveStatus" },
            Ids(window).ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("projects-list")]
    [CoversNode("projects-detail")]
    [CoversNode("projects-backlog-viewlet")]
    public void AProjectFileThatCannotBeRead_IsWarnedOf_WhereverTheProjectShows() => HeadlessShell.Run(() =>
    {
        var config = Config();
        var ops = Seed(config, "alpha", "First task");
        Directory.CreateDirectory(Path.Combine(config.ProjectDirectory, "broken"));
        File.WriteAllText(Path.Combine(config.ProjectDirectory, "broken", ".project"), "{ cut short");

        var list = new ProjectsViewModel(config);
        var listWindow = Show(new ProjectsView(list));
        list.SelectedProject = list.Projects.Single(p => p.FolderName == "alpha");
        Settle(listWindow);
        Assert.AreEqual(0, Warnings(listWindow).Count, "a file that reads is not warned of");

        list.SelectedProject = list.Projects.Single(p => p.FolderName == "broken");
        Settle(listWindow);
        CollectionAssert.AreEqual(new[] { list.SelectedProject.ReadFailureText }, Warnings(listWindow));
        listWindow.Close();

        var sound = Show(new ProjectDetailView(new ProjectDetailViewModel(ops, config, "alpha")));
        Assert.AreEqual(0, Warnings(sound).Count);
        sound.Close();

        var page = new ProjectDetailViewModel(ops, config, "broken");
        var pageWindow = Show(new ProjectDetailView(page));
        CollectionAssert.AreEqual(new[] { page.ReadFailureText }, Warnings(pageWindow));
        pageWindow.Close();

        var bar = new BacklogStatusViewletViewModel(config, Substitute.For<IShellServices>(), Path.Combine(config.ProjectDirectory, "broken"));
        var barWindow = Show(new BacklogStatusViewletView(bar), width: 600, height: 40);
        var said = Texts(barWindow);
        CollectionAssert.Contains(said, Str.Get("Projects.File.Unreadable"));
        CollectionAssert.DoesNotContain(said, Str.Get("Projects.Backlog.None"));
        barWindow.Close();
    });

    [TestMethod]
    [CoversNode("projects-list")]
    [CoversNode("projects-detail")]
    public void ABucketWithNothingInIt_AndAnEmptySelection_BindNothingThatIsNotThere() => HeadlessShell.Run(() =>
    {
        var config = Config();
        var ops = Seed(config, "alpha", "First task");
        var logDir = TestTemp.CreateSubdirectory("projects-bindings-").FullName;

        using (var logs = new LoggerFactory([new BindingErrorLogProvider(() => logDir)]))
        using (BindingErrorSink.Attach(logs))
        {
            var list = new ProjectsViewModel(config);
            var listWindow = Show(new ProjectsView(list));
            list.SelectedBucket = ProjectBucket.Archive;   // nothing archived: no project selected
            Settle(listWindow);
            list.SelectedBucket = ProjectBucket.Projects;
            Settle(listWindow);
            listWindow.Close();

            var detail = new ProjectDetailViewModel(ops, config, "alpha");
            var detailWindow = Show(new ProjectDetailView(detail));
            detail.SelectedItem = detail.Backlog[0];
            Settle(detailWindow);
            detail.SelectedItem = null;
            Settle(detailWindow);
            detailWindow.Close();
        }

        CollectionAssert.AreEqual(Array.Empty<string>(), AppLaunchRecipe.ReadBindingErrors(logDir).ToArray(),
            "a journey fails on each of these; an empty pane must leave its bindings nothing to look through");
    });
}
