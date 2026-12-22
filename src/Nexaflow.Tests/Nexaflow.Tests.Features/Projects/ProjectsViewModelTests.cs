using System.IO;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;

using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Tests.Features.Projects;

/// <summary>
/// <see cref="ProjectsViewModel"/> list/selection/context, bucket switching, and the archive/shelf/
/// reactivate move commands (driven through <see cref="FakeShellServices"/>, which performs the real
/// safe move), and the detail page's backlog board: its order, and Save offered only for edits not yet saved.
/// </summary>
[TestClass]
public class ProjectsViewModelTests
{
    private string _root = "";

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(TestTemp.Root, "nexaflow-projvm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TestCleanup]
    public void Teardown()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }

    private string ActiveDir  => Path.Combine(_root, "active");
    private string ShelfDir    => Path.Combine(_root, "shelf");
    private string ArchiveDir  => Path.Combine(_root, "archive");

    private ProjectsConfig Config(bool enabled = true)
    {
        Directory.CreateDirectory(ActiveDir);
        Directory.CreateDirectory(ShelfDir);
        Directory.CreateDirectory(ArchiveDir);
        return new ProjectsConfig
        {
            EnableProjects   = enabled,
            ProjectDirectory = ActiveDir,
            ShelfDirectory   = ShelfDir,
            ArchiveDirectory = ArchiveDir,
        };
    }

    private void Folder(string root, string name) => Directory.CreateDirectory(Path.Combine(root, name));

    /// <summary>Seeds one active-bucket project with a name, description, a completion criterion and a
    /// backlog item — written through <see cref="ProjectOperations"/> at schema v2 so the detail VM opens
    /// editable (not the legacy read-only path).</summary>
    private void Seed(ProjectsConfig cfg, string folder, string name)
    {
        Directory.CreateDirectory(Path.Combine(ActiveDir, folder));
        var ops = new ProjectOperations(cfg, ActiveDir);
        ops.ModifyProjectHeader(folder, name, "The alpha project description.");
        ops.SetCompletionCriteria(folder,
            [new CompletionCriterion { Text = "Ships to production", Status = CompletionStatus.Should }]);
        ops.AddToDo(folder, "Wire the widget", "Markdown notes for wiring the widget.");
    }

    // ── AI integration: enriched context + the read-only tool surface (list + detail pages) ──

    [TestMethod]
    [CoversNode("projects-ai-act")]
    [CoversNode("projects-ai-context")]
    public async Task AiTools_ListAndReadProjects_ThroughToolSurface()
    {
        var cfg = Config();
        Seed(cfg, "alpha", "Alpha");

        // ── List page ──
        var list = new ProjectsViewModel(cfg);

        // aspect 4: scope is the current bucket root so two Projects tabs stay distinguishable when pinned
        Assert.AreEqual(ActiveDir, list.GetSecurityContext());

        // enriched context names the actual project + its backlog summary (not just a bare count)
        StringAssert.Contains(list.GetContext(), "Alpha");
        StringAssert.Contains(list.GetContext(), "1 project");

        var listTools = list.GetClientTools();
        CollectionAssert.AreEquivalent(
            new[] { "list_projects", "read_project", "refresh_projects", "open_project", "open_project_files", "set_project_bucket",
                    "archive_project", "shelve_project", "reactivate_project" },
            listTools.Select(t => t.Name).ToArray(),
            "the Projects list AI act surface changed — update the tree's projects-ai-act leaves to match");
        CollectionAssert.AreEquivalent(
            new[] { "archive_project", "shelve_project", "reactivate_project" },
            listTools.Where(t => t.Safety != ToolSafety.SafeOperation).Select(t => t.Name).ToArray(),
            "only the tools that move a project's folder ask first");

        // list_projects enumerates the loaded projects
        var lp = await listTools.Single(t => t.Name == "list_projects")
                                .InvokeAsync(new JsonObject(), CancellationToken.None);
        Assert.IsFalse(lp.IsError);
        StringAssert.Contains(lp.ModelText, "Alpha");

        // read_project (no arg → selected project) returns description + criteria + backlog item detail
        var readTool = listTools.Single(t => t.Name == "read_project");
        var rSel = await readTool.InvokeAsync(new JsonObject(), CancellationToken.None);
        Assert.IsFalse(rSel.IsError);
        StringAssert.Contains(rSel.ModelText, "The alpha project description.");
        StringAssert.Contains(rSel.ModelText, "Ships to production");
        StringAssert.Contains(rSel.ModelText, "Wire the widget");

        // read_project by folder name works too
        var rByName = await readTool.InvokeAsync(new JsonObject { ["project"] = "alpha" }, CancellationToken.None);
        Assert.IsFalse(rByName.IsError);
        StringAssert.Contains(rByName.ModelText, "Wire the widget");

        // an unknown project is a recoverable error, not an exception
        var rMiss = await readTool.InvokeAsync(new JsonObject { ["project"] = "ghost" }, CancellationToken.None);
        Assert.IsTrue(rMiss.IsError);

        // ── Detail page ──
        var detail = new ProjectDetailViewModel(new ProjectOperations(cfg, ActiveDir), cfg, "alpha");

        // aspect 4: scope is this project's folder path
        Assert.AreEqual(Path.Combine(ActiveDir, "alpha"), detail.GetSecurityContext());

        // enriched context carries the real description, criteria and backlog item — not just a count
        var dctx = detail.GetContext();
        StringAssert.Contains(dctx, "Alpha");
        StringAssert.Contains(dctx, "alpha project description");
        StringAssert.Contains(dctx, "Ships to production");
        StringAssert.Contains(dctx, "Wire the widget");

        var detailTools = detail.GetClientTools();
        CollectionAssert.AreEquivalent(
            new[] { "read_project", "read_backlog_item", "read_project_history", "read_project_conversations", "open_project_conversation",
                    "show_backlog_item", "add_backlog_item", "edit_backlog_item", "set_backlog_item_status", "progress_backlog_item",
                    "delete_backlog_item", "add_completion_criterion", "edit_completion_criterion", "remove_completion_criterion",
                    "edit_project_details", "upgrade_project", "recall", "remember", "set_rule", "read_plan", "write_plan", "read_tasks", "write_task" },
            detailTools.Select(t => t.Name).ToArray(),
            "the Project Detail AI act surface changed — update the tree's projects-ai-act leaves to match");
        CollectionAssert.AreEquivalent(
            new[] { "read_project", "read_backlog_item", "read_project_history", "read_project_conversations", "open_project_conversation",
                    "show_backlog_item", "recall", "remember", "read_plan", "read_tasks" },
            detailTools.Where(t => t.Safety == ToolSafety.SafeOperation).Select(t => t.Name).ToArray(),
            "the reads run without asking; every tool that writes the project's files asks first");

        // read_project reads THIS project
        var dRead = await detailTools.Single(t => t.Name == "read_project")
                                     .InvokeAsync(new JsonObject(), CancellationToken.None);
        Assert.IsFalse(dRead.IsError);
        StringAssert.Contains(dRead.ModelText, "Wire the widget");

        // read_backlog_item (no arg → first item) returns the item's markdown detail
        var biTool = detailTools.Single(t => t.Name == "read_backlog_item");
        var bi = await biTool.InvokeAsync(new JsonObject(), CancellationToken.None);
        Assert.IsFalse(bi.IsError);
        StringAssert.Contains(bi.ModelText, "Wire the widget");
        StringAssert.Contains(bi.ModelText, "Markdown notes for wiring the widget.");

        // read_backlog_item by title works too
        var biByTitle = await biTool.InvokeAsync(new JsonObject { ["item"] = "Wire the widget" }, CancellationToken.None);
        Assert.IsFalse(biByTitle.IsError);
        StringAssert.Contains(biByTitle.ModelText, "Markdown notes");
    }

    [TestMethod]
    [CoversNode("projects-list-rows")]
    public void Disabled_ShowsNoProjects()
    {
        var vm = new ProjectsViewModel(Config(enabled: false));
        Assert.IsFalse(vm.IsEnabled);
        Assert.AreEqual(0, vm.ProjectCount);
        StringAssert.Contains(vm.GetContext(), "no projects");
    }

    [TestMethod]
    [CoversNode("projects-list-rows")]
    public void Enabled_LoadsProjects_AndSelectsFirst()
    {
        var cfg = Config();
        Folder(ActiveDir, "alpha");
        Folder(ActiveDir, "beta");

        var vm = new ProjectsViewModel(cfg);

        Assert.IsTrue(vm.IsEnabled);
        Assert.AreEqual(2, vm.ProjectCount);
        Assert.IsNotNull(vm.SelectedProject);
        StringAssert.Contains(vm.GetContext(), "2 project");
    }

    [TestMethod]
    [CoversNode("projects-list-rows")]
    public void Enabled_DisplayName_FallsBackToFolderName()
    {
        var cfg = Config();
        Folder(ActiveDir, "alpha");
        var vm = new ProjectsViewModel(cfg);
        Assert.AreEqual("alpha", vm.Projects.Single().DisplayName);
    }

    [TestMethod]
    [CoversNode("projects-open")]
    public void OpenProjectCommand_RaisesRequestWithAbsolutePath()
    {
        var cfg = Config();
        Folder(ActiveDir, "alpha");
        var vm = new ProjectsViewModel(cfg);
        string? requested = null;
        vm.OpenProjectRequested += p => requested = p;

        vm.OpenProjectCommand.Execute(vm.Projects.Single());

        Assert.AreEqual(Path.Combine(ActiveDir, "alpha"), requested);
    }

    [TestMethod]
    [CoversNode("projects-open")]
    public void OpenFilesCommand_RaisesRequestWithAbsolutePath()
    {
        var cfg = Config();
        Folder(ActiveDir, "alpha");
        var vm = new ProjectsViewModel(cfg);
        string? requested = null;
        vm.OpenFilesRequested += p => requested = p;

        vm.OpenFilesCommand.Execute(vm.Projects.Single());

        Assert.AreEqual(Path.Combine(ActiveDir, "alpha"), requested);
    }

    [TestMethod]
    [CoversNode("projects-buckets-tabs")]
    public void SelectedBucket_Shelf_LoadsFromShelfDirectory()
    {
        var cfg = Config();
        Folder(ActiveDir, "alpha");
        Folder(ShelfDir, "gamma");
        var vm = new ProjectsViewModel(cfg) { SelectedBucket = ProjectBucket.Shelf };

        Assert.AreEqual(1, vm.ProjectCount);
        Assert.AreEqual("gamma", vm.Projects.Single().DisplayName);
        Assert.IsFalse(vm.CanArchiveOrShelf);
        Assert.IsTrue(vm.CanReactivate);
    }

    [TestMethod]
    [CoversNode("projects-bucket-actions")]
    [CoversNode("projects-buckets")]
    public void ArchiveCommand_MovesFolderToArchive_AndReloads()
    {
        var cfg = Config();
        Folder(ActiveDir, "alpha");
        var shell = new FakeShellServices();
        var vm = new ProjectsViewModel(cfg, shell);

        vm.ArchiveCommand.Execute(vm.Projects.Single());

        Assert.AreEqual(1, shell.Moves.Count);
        Assert.IsTrue(Directory.Exists(Path.Combine(ArchiveDir, "alpha")), "folder should now be under archive");
        Assert.IsFalse(Directory.Exists(Path.Combine(ActiveDir, "alpha")), "source should be gone after a safe move");
        Assert.IsFalse(vm.IsMoving);
        Assert.AreEqual(0, vm.ProjectCount, "the active bucket reloads without the moved project");
    }

    [TestMethod]
    [CoversNode("projects-bucket-actions")]
    [CoversNode("projects-buckets")]
    public void ReactivateCommand_MovesFromShelfToProjects()
    {
        var cfg = Config();
        Folder(ShelfDir, "gamma");
        var shell = new FakeShellServices();
        var vm = new ProjectsViewModel(cfg, shell) { SelectedBucket = ProjectBucket.Shelf };

        vm.ReactivateCommand.Execute(vm.Projects.Single());

        Assert.IsTrue(Directory.Exists(Path.Combine(ActiveDir, "gamma")));
        Assert.IsFalse(Directory.Exists(Path.Combine(ShelfDir, "gamma")));
    }

    // ── ProjectSummary text helper (pure) ───────────────────────────────────

    [TestMethod]
    [CoversNode("projects-list-rows")]
    public void DescriptionPreview_TakesFirstTwoNonEmptyLines()
    {
        Assert.AreEqual("line one line two", ProjectSummary.Preview("line one\n\nline two\nline three"));
    }

    // ── The backlog board: order and unsaved edits ────────────────────────

    [TestMethod]
    [CoversNode("projects-backlog-reorder")]
    public void DraggingAnItem_MovesItInTheBacklog_AndThatOrderIsSaved()
    {
        var cfg = Config();
        Seed(cfg, "alpha", "Alpha");
        var ops = new ProjectOperations(cfg, ActiveDir);
        ops.AddToDo("alpha", "Second");
        ops.AddToDo("alpha", "Third");
        var detail = new ProjectDetailViewModel(ops, cfg, "alpha");
        var third = detail.Backlog.Single(b => b.Title == "Third");

        // Dropped in the gap before the first row.
        detail.MoveBacklogItemCommand.Execute(new ReorderRequest(third, 0));

        CollectionAssert.AreEqual(new[] { "Third", "Wire the widget", "Second" }, detail.Backlog.Select(b => b.Title).ToArray());
        CollectionAssert.AreEqual(new[] { "Third", "Wire the widget", "Second" }, detail.ShownBacklog.Select(b => b.Title).ToArray());
        CollectionAssert.AreEqual(new[] { "Third", "Wire the widget", "Second" },
            ops.GetProjectInfo("alpha").Backlog.Select(b => b.Title).ToArray(), "the order is the project's, kept in its file");
    }

    [TestMethod]
    [CoversNode("projects-backlog-reorder")]
    public async Task WhileASearchNarrowsTheBoard_ItemsCannotBeDragged()
    {
        var cfg = Config();
        Seed(cfg, "alpha", "Alpha");
        new ProjectOperations(cfg, ActiveDir).AddToDo("alpha", "Second");
        var detail = new ProjectDetailViewModel(new ProjectOperations(cfg, ActiveDir), cfg, "alpha");
        var second = detail.Backlog.Single(b => b.Title == "Second");

        await detail.SearchAsync(SearchSyntax.ParseRequest("Second"), display: true, default);

        Assert.IsFalse(detail.MoveBacklogItemCommand.CanExecute(new ReorderRequest(second, 0)),
            "a drop between two rows of a narrowed board would not say where the item goes among the hidden ones");
    }

    [TestMethod]
    [CoversNode("projects-backlog-editor")]
    public void Save_IsOfferedOnlyWhileTheItemHoldsEditsNotYetSaved()
    {
        var cfg = Config();
        Seed(cfg, "alpha", "Alpha");
        var ops = new ProjectOperations(cfg, ActiveDir);
        var detail = new ProjectDetailViewModel(ops, cfg, "alpha");
        var item = detail.Backlog.Single();
        detail.SelectedItem = item;

        Assert.IsFalse(item.HasUnsavedChanges);
        Assert.IsFalse(detail.SaveItemCommand.CanExecute(null), "nothing to save");

        item.Title = "Wire the widget twice";
        Assert.IsTrue(item.HasUnsavedChanges);
        Assert.IsTrue(detail.SaveItemCommand.CanExecute(null));

        detail.SaveItemCommand.Execute(null);

        Assert.IsFalse(item.HasUnsavedChanges);
        Assert.IsFalse(detail.SaveItemCommand.CanExecute(null));
        Assert.AreEqual("Wire the widget twice", ops.GetProjectInfo("alpha").Backlog.Single().Title);
    }
}
