using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;

using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Projects;

/// <summary>
/// End-to-end behaviour of <see cref="ProjectOperations"/> over a private temp project directory:
/// project/backlog CRUD (v2: markdown description, configurable status keys, completion criteria) plus
/// the transactional file path (which transitively exercises <c>TransactionalFileService</c>).
/// </summary>
[TestClass]
public class ProjectOperationsTests
{
    private string _root = "";
    private ProjectOperations _ops = null!;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(TestTemp.Root, "nexaflow-proj-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _ops = new ProjectOperations(new ProjectsConfig { EnableProjects = true, ProjectDirectory = _root });
    }

    [TestCleanup]
    public void Teardown()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }

    private string NewFolder(string name = "proj")
    {
        Directory.CreateDirectory(Path.Combine(_root, name));
        return name;
    }

    private string Tx(string folder) => _ops.StartTransaction(folder);

    // ── Listing & loading ────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("projects-store")]
    public void RootPath_IsConfiguredDirectory()
        => Assert.AreEqual(_root, _ops.RootPath);

    [TestMethod]
    [CoversNode("projects-store")]
    public void GetProjectListTyped_IsEmpty_WhenRootMissing()
    {
        var ops = new ProjectOperations(new ProjectsConfig { ProjectDirectory = Path.Combine(_root, "nope") });
        Assert.AreEqual(0, ops.GetProjectListTyped().Count);
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void GetProjectListTyped_FallsBackToFolderName_WhenUnnamed()
    {
        NewFolder("alpha");
        var list = _ops.GetProjectListTyped();
        Assert.AreEqual(1, list.Count);
        Assert.AreEqual(("alpha", "alpha"), list[0]);
    }

    [TestMethod]
    [CoversNode("projects-list-rows")]
    public void GetProjectListTyped_UsesProjectName_WhenSet()
    {
        var f = NewFolder("alpha");
        _ops.ModifyProjectHeader(f, "Cool Project", "desc");
        CollectionAssert.Contains(_ops.GetProjectListTyped(), ("alpha", "Cool Project"));
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void GetProjectInfo_MissingProjectFile_NamesAfterFolder()
        => Assert.AreEqual("alpha", _ops.GetProjectInfo(NewFolder("alpha")).Name);

    [TestMethod]
    [CoversNode("projects-store")]
    public void GetProjectInfo_EmptyFolderName_Throws()
        => Assert.ThrowsExactly<ArgumentException>(() => _ops.GetProjectInfo(""));

    [TestMethod]
    [CoversNode("projects-store")]
    public void GetProjectInfo_NonexistentFolder_Throws()
        => Assert.ThrowsExactly<ArgumentException>(() => _ops.GetProjectInfo("ghost"));

    [TestMethod]
    [CoversNode("projects-store")]
    public void SaveProject_StampsCurrentSchemaVersion()
    {
        var f = NewFolder();
        _ops.ModifyProjectHeader(f, "Name", "desc");
        Assert.AreEqual(ProjectInfo.CurrentSchemaVersion, _ops.GetProjectInfo(f).SchemaVersion);
    }

    // ── Metadata ─────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("projects-edit-fields")]
    public void ModifyProjectHeader_Persists_AndStampsLastUpdate()
    {
        var f = NewFolder();
        _ops.ModifyProjectHeader(f, "Name", "Description");
        var info = _ops.GetProjectInfo(f);
        Assert.AreEqual("Name", info.Name);
        Assert.AreEqual("Description", info.Description);
        Assert.IsNotNull(info.LastUpdate);
    }

    [TestMethod]
    [CoversNode("projects-edit-fields")]
    public void SetCompletionCriteria_Persists()
    {
        var f = NewFolder();
        _ops.SetCompletionCriteria(f,
        [
            new CompletionCriterion { Text = "ships", Status = CompletionStatus.Done },
            new CompletionCriterion { Text = "documented", Status = CompletionStatus.Should },
        ]);
        var criteria = _ops.GetProjectInfo(f).CompletionCriteria;
        Assert.AreEqual(2, criteria.Count);
        Assert.AreEqual("ships", criteria[0].Text);
        Assert.AreEqual(CompletionStatus.Done, criteria[0].Status);
    }

    // ── Backlog ──────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("projects-backlog-add")]
    public void AddToDo_AppearsInBacklog_AtFirstStatus()
    {
        var f = NewFolder();
        var id = _ops.AddToDo(f, "Write tests", "now");
        var item = _ops.GetProjectInfo(f).Backlog.Single();
        Assert.AreEqual(id, item.Id);
        Assert.AreEqual("Write tests", item.Title);
        Assert.AreEqual("now", item.Description);
        Assert.AreEqual("NotStarted", item.StatusKey);
    }

    [TestMethod]
    [CoversNode("projects-backlog-progress")]
    [CoversNode("projects-backlog-states")]
    public void ProgressToDo_AdvancesThroughTheChain_ReturningLabels()
    {
        var f = NewFolder();
        var id = _ops.AddToDo(f, "x");
        Assert.AreEqual("Awaiting Design", _ops.ProgressToDo(f, id));
        Assert.AreEqual("Awaiting Design Review", _ops.ProgressToDo(f, id));
    }

    [TestMethod]
    [CoversNode("projects-backlog-progress")]
    public void ProgressToDo_StopsAtLastNonTerminal()
    {
        var f = NewFolder();
        var id = _ops.AddToDo(f, "x");
        _ops.SetToDoStatus(f, id, "AwaitingFinalisation");
        Assert.IsFalse(_ops.CanProgress("AwaitingFinalisation"));
        Assert.AreEqual("Awaiting Finalisation", _ops.ProgressToDo(f, id));   // unchanged
        Assert.AreEqual("AwaitingFinalisation", _ops.GetProjectInfo(f).Backlog.Single().StatusKey);
    }

    [TestMethod]
    [CoversNode("projects-backlog-progress")]
    public void ProgressToDo_MissingId_Throws()
        => Assert.ThrowsExactly<ArgumentException>(() => _ops.ProgressToDo(NewFolder(), Guid.NewGuid()));

    [TestMethod]
    [CoversNode("projects-backlog-editor")]
    public void SetToDoStatus_SetsAnyStatus()
    {
        var f = NewFolder();
        var id = _ops.AddToDo(f, "x");
        _ops.SetToDoStatus(f, id, "AwaitingTestReview");
        Assert.AreEqual("AwaitingTestReview", _ops.GetProjectInfo(f).Backlog.Single().StatusKey);
    }

    [TestMethod]
    [CoversNode("projects-backlog-states")]
    public void CancelToDo_SetsTerminalCancelled()
    {
        var f = NewFolder();
        var id = _ops.AddToDo(f, "x");
        _ops.CancelToDo(f, id);
        Assert.AreEqual("Cancelled", _ops.GetProjectInfo(f).Backlog.Single().StatusKey);
    }

    [TestMethod]
    [CoversNode("projects-backlog-delete")]
    public void RemoveToDo_DropsItem()
    {
        var f = NewFolder();
        var id = _ops.AddToDo(f, "x");
        _ops.RemoveToDo(f, id);
        Assert.AreEqual(0, _ops.GetProjectInfo(f).Backlog.Count);
    }

    [TestMethod]
    [CoversNode("projects-backlog-editor")]
    public void ModifyToDo_TitleAndDescription_Persist()
    {
        var f = NewFolder();
        var id = _ops.AddToDo(f, "x");
        _ops.ModifyToDo(f, id, "renamed", "## Notes\n\nbody");
        var item = _ops.GetProjectInfo(f).Backlog.Single();
        Assert.AreEqual("renamed", item.Title);
        StringAssert.Contains(item.Description, "## Notes");
    }

    [TestMethod]
    [CoversNode("projects-backlog-states")]
    public void UnknownStatusKey_ResolvesInvalidSentinel()
    {
        var cfg = new ProjectsConfig();
        var def = cfg.Resolve("no-such-status");
        Assert.IsFalse(def.IsValid);
        Assert.IsFalse(new ProjectOperations(cfg).CanProgress("no-such-status"), "an unknown status is never progressable");
    }

    [TestMethod]
    public void GetToDos_Placeholder_WhenEmpty()
        => StringAssert.Contains(_ops.GetToDos(NewFolder()), "No backlog items");

    [TestMethod]
    [CoversNode("projects-summary-markdown")]
    public void GetProjectDetails_IncludesNameAndPerStatusBacklog()
    {
        var f = NewFolder();
        _ops.ModifyProjectHeader(f, "Proj", "");
        _ops.AddToDo(f, "task");
        var md = _ops.GetProjectDetails(f);
        StringAssert.Contains(md, "# Proj");
        StringAssert.Contains(md, "Not Started");
    }

    [TestMethod]
    [CoversNode("projects-summary-markdown")]
    public void GetBacklogStatusMarkdown_EmitsMermaidPie_WhenItemsPresent()
    {
        var f = NewFolder();
        _ops.AddToDo(f, "task");
        var md = _ops.GetBacklogStatusMarkdown(_ops.GetProjectInfo(f));
        StringAssert.Contains(md, "```mermaid");
        StringAssert.Contains(md, "pie");
        StringAssert.Contains(md, "Not Started");
    }

    // ── Transactional file operations ────────────────────────────────────────

    [TestMethod]
    [CoversNode("projects-store")]
    public void StartTransaction_ReturnsScopedId()
    {
        var f = NewFolder("proj");
        StringAssert.StartsWith(Tx(f), "FT_proj_");
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void StartTransaction_NonexistentFolder_Throws()
        => Assert.ThrowsExactly<ArgumentException>(() => _ops.StartTransaction("ghost"));

    [TestMethod]
    [CoversNode("projects-store")]
    public void WriteNewProjectFile_CreatesFile_OnCommit()
    {
        var f = NewFolder();
        var tx = Tx(f);
        _ops.WriteNewProjectFile(tx, f, "docs/readme.md", "hello");
        _ops.CompleteTransaction(tx);

        Assert.AreEqual("hello", File.ReadAllText(Path.Combine(_root, f, "docs", "readme.md")));
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void WriteNewProjectFile_ExistingFile_Throws()
    {
        var f = NewFolder();
        File.WriteAllText(Path.Combine(_root, f, "exists.txt"), "x");
        var tx = Tx(f);
        Assert.ThrowsExactly<InvalidOperationException>(() => _ops.WriteNewProjectFile(tx, f, "exists.txt", "y"));
    }

    [TestMethod]
    public void ReplaceProjectFileContents_UniqueMatch_Replaces()
    {
        var f = NewFolder();
        File.WriteAllText(Path.Combine(_root, f, "a.txt"), "the quick brown fox");
        var tx = Tx(f);
        _ops.ReplaceProjectFileContents(tx, f, "a.txt", "quick", "slow");
        _ops.CompleteTransaction(tx);
        StringAssert.Contains(File.ReadAllText(Path.Combine(_root, f, "a.txt")), "the slow brown fox");
    }

    [TestMethod]
    public void ReplaceProjectFileContents_NoMatch_Throws()
    {
        var f = NewFolder();
        File.WriteAllText(Path.Combine(_root, f, "a.txt"), "abc");
        var tx = Tx(f);
        Assert.ThrowsExactly<ArgumentException>(() => _ops.ReplaceProjectFileContents(tx, f, "a.txt", "zzz", "q"));
    }

    [TestMethod]
    public void ReplaceProjectFileContents_AmbiguousMatch_Throws()
    {
        var f = NewFolder();
        File.WriteAllText(Path.Combine(_root, f, "a.txt"), "dup dup");
        var tx = Tx(f);
        Assert.ThrowsExactly<InvalidOperationException>(() => _ops.ReplaceProjectFileContents(tx, f, "a.txt", "dup", "q"));
    }

    [TestMethod]
    public void DeleteProjectFile_RemovesIt()
    {
        var f = NewFolder();
        File.WriteAllText(Path.Combine(_root, f, "gone.txt"), "x");
        var tx = Tx(f);
        _ops.DeleteProjectFile(tx, f, "gone.txt");
        _ops.CompleteTransaction(tx);
        Assert.IsFalse(File.Exists(Path.Combine(_root, f, "gone.txt")));
    }

    [TestMethod]
    public void MoveProjectFile_ExistingDestination_Throws()
    {
        var f = NewFolder();
        File.WriteAllText(Path.Combine(_root, f, "src.txt"), "x");
        File.WriteAllText(Path.Combine(_root, f, "dst.txt"), "y");
        var tx = Tx(f);
        Assert.ThrowsExactly<InvalidOperationException>(() => _ops.MoveProjectFile(tx, f, "src.txt", "dst.txt"));
    }

    [TestMethod]
    public void Abandon_RestoresModifiedFile()
    {
        var f = NewFolder();
        var path = Path.Combine(_root, f, "a.txt");
        File.WriteAllText(path, "original");
        var tx = Tx(f);
        _ops.ReplaceProjectFileContents(tx, f, "a.txt", "original", "changed");
        Assert.AreEqual("changed", File.ReadAllText(path));

        _ops.AbandonTransaction(tx);
        Assert.AreEqual("original", File.ReadAllText(path), "rollback should restore the backup");
    }

    [TestMethod]
    public void Abandon_RemovesNewlyWrittenFile()
    {
        var f = NewFolder();
        var tx = Tx(f);
        _ops.WriteNewProjectFile(tx, f, "fresh.txt", "data");
        var path = Path.Combine(_root, f, "fresh.txt");
        Assert.IsTrue(File.Exists(path));

        _ops.AbandonTransaction(tx);
        Assert.IsFalse(File.Exists(path), "rollback should remove files created in the transaction");
    }

    [TestMethod]
    public void WriteNewProjectFile_PathTraversal_Throws()
    {
        var f = NewFolder();
        var tx = Tx(f);
        Assert.ThrowsExactly<ArgumentException>(() => _ops.WriteNewProjectFile(tx, f, @"..\..\escape.txt", "x"));
    }

    [TestMethod]
    public void GetProjectFileContents_Missing_Throws()
        => Assert.ThrowsExactly<ArgumentException>(() => _ops.GetProjectFileContents(NewFolder(), "absent.txt"));

    [TestMethod]
    [CoversNode("projects-backlog-reorder")]
    public void MoveToDo_PutsTheItemWhereItWasDropped_AndKeepsTheRestInOrder()
    {
        var f = NewFolder();
        var a = _ops.AddToDo(f, "A");
        _ops.AddToDo(f, "B");
        var c = _ops.AddToDo(f, "C");

        _ops.MoveToDo(f, c, 0);
        CollectionAssert.AreEqual(new[] { "C", "A", "B" }, _ops.GetProjectInfo(f).Backlog.Select(i => i.Title).ToArray());

        _ops.MoveToDo(f, a, 99);   // past the end: held inside the backlog
        CollectionAssert.AreEqual(new[] { "C", "B", "A" }, _ops.GetProjectInfo(f).Backlog.Select(i => i.Title).ToArray());

        Assert.ThrowsExactly<ArgumentException>(() => _ops.MoveToDo(f, Guid.NewGuid(), 0));
    }

    [TestMethod]
    [CoversNode("projects-list-rows")]
    public void GetProjectSummaries_ReadsEachProject_NamingAnUnnamedOneAfterItsFolder()
    {
        var named = NewFolder("named");
        _ops.ModifyProjectHeader(named, "Named project", "First line\n\nSecond line\nThird line");
        _ops.AddToDo(named, "Item");
        NewFolder("bare");

        var summaries = _ops.GetProjectSummaries().OrderBy(s => s.FolderName).ToList();

        Assert.AreEqual(2, summaries.Count);
        Assert.AreEqual("bare", summaries[0].DisplayName, "nothing written yet: named after its folder");
        Assert.AreEqual(0, summaries[0].BacklogCount);
        Assert.AreEqual("Named project", summaries[1].DisplayName);
        Assert.AreEqual(Path.Combine(_ops.RootPath, "named"), summaries[1].FolderPath);
        Assert.AreEqual("First line Second line", summaries[1].DescriptionPreview);
        Assert.AreEqual(1, summaries[1].BacklogCount);
        StringAssert.StartsWith(summaries[1].DetailMarkdown, "```mermaid", "the summary pane leads with the backlog by status");
    }

    [TestMethod]
    [CoversNode("projects-list-rows")]
    public void GetProjectSummaries_IsEmpty_WhenRootMissing()
    {
        var ops = new ProjectOperations(new ProjectsConfig { ProjectDirectory = Path.Combine(_root, "nowhere") });
        Assert.AreEqual(0, ops.GetProjectSummaries().Count);
    }
}
