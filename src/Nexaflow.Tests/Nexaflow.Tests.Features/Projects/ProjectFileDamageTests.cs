using System.IO;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Projects;

/// <summary>
/// A project's file that cannot be read is never written over: reading it fails instead of standing an empty project in, and
/// the pages and the assistant are told. Each test works in its own temp projects folder.
/// </summary>
[TestClass]
public class ProjectFileDamageTests
{
    private const string Truncated = """{ "SchemaVersion": 2, "Name": "Alpha", "Backlog": [ { "Title": "Wire""";

    private string _root = string.Empty;
    private ProjectsConfig _config = null!;
    private ProjectOperations _ops = null!;

    [TestInitialize]
    public void Setup()
    {
        _root   = TestTemp.CreateSubdirectory("proj-damage-").FullName;
        _config = new ProjectsConfig { EnableProjects = true, ProjectDirectory = _root };
        _ops    = new ProjectOperations(_config);
    }

    private string FileOf(string folder) => Path.Combine(_root, folder, ".project");

    private string Write(string folder, string contents)
    {
        Directory.CreateDirectory(Path.Combine(_root, folder));
        File.WriteAllText(FileOf(folder), contents);
        return folder;
    }

    /// <summary>Every way the store writes a project.</summary>
    private Action[] Saves(string folder) =>
    [
        () => _ops.ModifyProjectHeader(folder, "New name", "New description"),
        () => _ops.SetCompletionCriteria(folder, []),
        () => _ops.AddToDo(folder, "New item"),
        () => _ops.ProgressToDo(folder, Guid.Empty),
        () => _ops.SetToDoStatus(folder, Guid.Empty, "NotStarted"),
        () => _ops.ModifyToDo(folder, Guid.Empty, "title"),
        () => _ops.CancelToDo(folder, Guid.Empty),
        () => _ops.RemoveToDo(folder, Guid.Empty),
        () => _ops.MoveToDo(folder, Guid.Empty, 0),
        () => _ops.UpgradeSchema(folder),
    ];

    [TestMethod]
    [CoversNode("projects-store-damage")]
    [DataRow(Truncated, DisplayName = "cut short")]
    [DataRow("not json at all", DisplayName = "not JSON")]
    [DataRow("[1, 2]", DisplayName = "not an object")]
    [DataRow("""{ "SchemaVersion": "two", "Name": "Alpha" }""", DisplayName = "schema version not a number")]
    [DataRow("""{ "SchemaVersion": 2, "CompletionCriteria": [ { "Text": "x", "Status": "Maybe" } ] }""", DisplayName = "unknown value")]
    [DataRow("""{ "SchemaVersion": 2, "Backlog": "gone" }""", DisplayName = "backlog not a list")]
    [DataRow("""{ "name": "a", "name": "b" }""", DisplayName = "a name written twice")]
    [DataRow("""{ "name": "Old", "backlog": { "title": "one" } }""", DisplayName = "old format, backlog not a list")]
    [DataRow("""{ "name": "Old", "backlog": [ "one" ] }""", DisplayName = "old format, backlog entry not an item")]
    [DataRow("""{ "name": "Old", "objectives": [ 3 ] }""", DisplayName = "old format, objective not text")]
    public void AFileThatCannotBeRead_IsReportedAndNeverWrittenOver(string contents)
    {
        var folder = Write("alpha", contents);
        var before = File.ReadAllBytes(FileOf(folder));

        var failure = Assert.ThrowsExactly<ProjectFileException>(() => _ops.GetProjectInfo(folder));
        Assert.AreEqual(FileOf(folder), failure.FilePath);
        foreach (var save in Saves(folder))
            Assert.ThrowsExactly<ProjectFileException>(save);

        CollectionAssert.AreEqual(before, File.ReadAllBytes(FileOf(folder)), "the file is as it was");
    }

    [TestMethod]
    [CoversNode("projects-store-damage")]
    public void AFileAnotherProgramHolds_IsUnreadableRatherThanEmpty()
    {
        var folder = Write("alpha", """{ "SchemaVersion": 2, "Name": "Alpha" }""");

        using (new FileStream(FileOf(folder), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsExactly<ProjectFileException>(() => _ops.GetProjectInfo(folder));
            Assert.ThrowsExactly<ProjectFileException>(() => _ops.AddToDo(folder, "New item"));
        }

        Assert.AreEqual("Alpha", _ops.GetProjectInfo(folder).Name);
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void AnEmptyFile_HoldsNothing_SoItIsAProjectToFillIn()
    {
        var folder = Write("alpha", "  \r\n");

        Assert.AreEqual("alpha", _ops.GetProjectInfo(folder).Name);
        _ops.AddToDo(folder, "First");

        Assert.AreEqual("First", _ops.GetProjectInfo(folder).Backlog.Single().Title);
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void ListsWrittenAsNull_ReadAsEmpty()
    {
        var folder = Write("alpha", """{ "SchemaVersion": 2, "Name": "Alpha", "Backlog": null, "CompletionCriteria": [ null ] }""");

        var info = _ops.GetProjectInfo(folder);

        Assert.AreEqual(0, info.Backlog.Count);
        Assert.AreEqual(0, info.CompletionCriteria.Count);
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void ASave_LeavesNoWorkingFileBehind()
    {
        Directory.CreateDirectory(Path.Combine(_root, "alpha"));

        var first = _ops.AddToDo("alpha", "First");
        _ops.ModifyToDo("alpha", first, "Renamed");
        _ops.ModifyProjectHeader("alpha", "Alpha", "Described");

        CollectionAssert.AreEquivalent(
            new[] { ".nf/.gitignore", ".nf/project.json", ".nf/activity.jsonl", $".nf/items/{first}.md" },
            Directory.GetFiles(Path.Combine(_root, "alpha"), "*", SearchOption.AllDirectories)
                     .Select(path => Path.GetRelativePath(Path.Combine(_root, "alpha"), path).Replace('\\', '/')).ToArray());
    }

    [TestMethod]
    [CoversNode("projects-store-damage")]
    public void AnItemThatCannotBeRead_IsNamed_AndNeverWrittenOver()
    {
        Directory.CreateDirectory(Path.Combine(_root, "alpha"));
        var item = _ops.AddToDo("alpha", "First");
        var path = ProjectStore.ItemPath(Path.Combine(_root, "alpha"), item);
        File.WriteAllText(path, "title: no fence");

        var failure = Assert.ThrowsExactly<ProjectFileException>(() => _ops.GetProjectInfo("alpha"));
        Assert.AreEqual(path, failure.FilePath);
        StringAssert.Contains(failure.Reason, Path.GetFileName(path));
        Assert.ThrowsExactly<ProjectFileException>(() => _ops.ModifyToDo("alpha", item, "Renamed"));
        Assert.ThrowsExactly<ProjectFileException>(() => _ops.SetToDoStatus("alpha", item, "Cancelled"));

        Assert.AreEqual("title: no fence", File.ReadAllText(path));
    }

    [TestMethod]
    [CoversNode("projects-list-rows")]
    public async Task TheList_NamesAProjectItCannotRead_AndSaysSoToTheAssistant()
    {
        Write("broken", Truncated);
        Write("sound", """{ "SchemaVersion": 2, "Name": "Sound" }""");

        var list = new ProjectsViewModel(_config);

        var broken = list.Projects.Single(p => p.FolderName == "broken");
        Assert.IsTrue(broken.IsUnreadable);
        Assert.AreEqual("broken", broken.DisplayName);
        Assert.IsFalse(list.Projects.Single(p => p.FolderName == "sound").IsUnreadable);
        StringAssert.Contains(list.GetContext(), "cannot be read");

        var tools  = list.GetClientTools();
        var listed = await tools.Single(t => t.Name == "list_projects").InvokeAsync(new JsonObject(), CancellationToken.None);
        StringAssert.Contains(listed.ModelText, "cannot be read");
        var read = await tools.Single(t => t.Name == "read_project")
                              .InvokeAsync(new JsonObject { ["project"] = "broken" }, CancellationToken.None);
        Assert.IsTrue(read.IsError);
        StringAssert.Contains(read.ModelText, "cannot be read");
    }

    [TestMethod]
    [CoversNode("projects-detail")]
    public async Task TheProjectPage_OnAFileItCannotRead_IsReadOnlyAndSaysWhy()
    {
        Write("alpha", Truncated);

        var page = new ProjectDetailViewModel(_ops, _config, "alpha");

        Assert.IsTrue(page.IsUnreadable);
        Assert.IsTrue(page.IsReadOnly);
        Assert.IsFalse(page.NeedsUpgrade, "not offered an upgrade that would write the file");
        StringAssert.Contains(page.GetContext(), "cannot be read");

        page.ProjectName = "Renamed";
        page.Description = "Rewritten";
        page.NewTodoTitle = "New item";
        page.AddTodoCommand.Execute(null);
        page.AddCriterionCommand.Execute(null);
        Assert.AreEqual(Truncated, File.ReadAllText(FileOf("alpha")));

        foreach (var tool in page.GetClientTools())
        {
            var answer = await tool.InvokeAsync(new JsonObject(), CancellationToken.None);
            Assert.IsTrue(answer.IsError, tool.Name);
            StringAssert.Contains(answer.ModelText, "cannot be read", tool.Name);
        }
    }

    [TestMethod]
    [CoversNode("projects-detail")]
    public void AFileDamagedUnderAnOpenPage_IsLeftAsItIs_AndReadAgainOnceRepaired()
    {
        Directory.CreateDirectory(Path.Combine(_root, "alpha"));
        _ops.AddToDo("alpha", "Wire the widget");
        var file  = ProjectStore.HeaderPath(Path.Combine(_root, "alpha"));
        var sound = File.ReadAllText(file);
        var page  = new ProjectDetailViewModel(_ops, _config, "alpha");
        File.WriteAllText(file, Truncated);

        page.NewTodoTitle = "Another";
        page.AddTodoCommand.Execute(null);

        Assert.AreEqual(Truncated, File.ReadAllText(file));
        Assert.IsTrue(page.IsUnreadable);
        Assert.IsTrue(page.IsReadOnly);
        Assert.AreEqual("Wire the widget", page.Backlog.Single().Title, "what was read stays on screen, and nothing is added");
        Assert.AreEqual("Another", page.NewTodoTitle, "what was typed is kept");

        File.WriteAllText(file, sound);
        page.Reinitialize([]);

        Assert.IsFalse(page.IsUnreadable);
        Assert.IsFalse(page.IsReadOnly);
    }

    [TestMethod]
    [CoversNode("projects-backlog-viewlet")]
    public void TheFolderBar_SaysTheFileCannotBeRead_RatherThanThatThereIsNoBacklog()
    {
        Write("alpha", Truncated);

        var bar = new BacklogStatusViewletViewModel(_config, Substitute.For<IShellServices>(), Path.Combine(_root, "alpha"));

        Assert.IsTrue(bar.IsUnreadable);
        Assert.IsFalse(bar.HasNoBacklog);
        Assert.IsFalse(bar.HasTallies);
    }
}
