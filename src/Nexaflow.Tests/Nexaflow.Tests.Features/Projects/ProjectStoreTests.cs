using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Projects;

/// <summary>The <c>.nf</c> folder: what each change writes, what is kept of what is not known, the history, and a page open
/// over files somebody else changes. Each test works in its own temp projects folder.</summary>
[TestClass]
public class ProjectStoreTests
{
    private sealed class SetClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly SetClock _clock = new();
    private string _project = string.Empty;
    private ProjectsConfig _config = null!;
    private ProjectOperations _ops = null!;

    [TestInitialize]
    public void Setup()
    {
        var root = TestTemp.CreateSubdirectory("proj-store-").FullName;
        _project = Directory.CreateDirectory(Path.Combine(root, "alpha")).FullName;
        _config  = new ProjectsConfig { EnableProjects = true, ProjectDirectory = root };
        _ops     = new ProjectOperations(_config, clock: _clock);
    }

    private string ItemFile(Guid id) => ProjectStore.ItemPath(_project, id);

    private Dictionary<string, string> Files() =>
        Directory.GetFiles(Path.Combine(_project, ".nf"), "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllText);

    /// <summary>The files that differ after <paramref name="change"/>, history aside.</summary>
    private string[] WrittenBy(Action change)
    {
        var before = Files();
        change();
        return [.. Files().Where(file => !file.Key.EndsWith("activity.jsonl") && (!before.TryGetValue(file.Key, out var was) || was != file.Value))
                          .Select(file => file.Key)];
    }

    [TestMethod]
    [CoversNode("projects-store-item-files")]
    [DataRow("plain")]
    [DataRow("a: b # c")]
    [DataRow("\"quoted\" and 'more'")]
    [DataRow("- dash")]
    [DataRow("two\nlines\tand a tab")]
    [DataRow(" padded ")]
    [DataRow("été — ✓")]
    [DataRow("ends with:")]
    public void AHeadingValue_ReadsBackAsWritten(string value)
    {
        var file = new HeadedMarkdown { ["title"] = value, Body = "---\nbody\r\n\n" };

        var read = HeadedMarkdown.Parse(file.ToString());

        Assert.AreEqual(value, read["title"]);
        Assert.AreEqual("---\nbody\r\n\n", read.Body);
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void AChange_WritesOnlyTheFileOfWhatChanged()
    {
        var one = _ops.AddToDo("alpha", "One");
        var two = _ops.AddToDo("alpha", "Two");
        var three = _ops.AddToDo("alpha", "Three");

        CollectionAssert.AreEqual(new[] { ItemFile(one) }, WrittenBy(() => _ops.ModifyToDo("alpha", one, "Uno")));
        CollectionAssert.AreEqual(new[] { ItemFile(two) }, WrittenBy(() => _ops.ProgressToDo("alpha", two)));
        CollectionAssert.AreEqual(new[] { ItemFile(three) }, WrittenBy(() => _ops.MoveToDo("alpha", three, 0)));
        CollectionAssert.AreEqual(new[] { ProjectStore.HeaderPath(_project) }, WrittenBy(() => _ops.ModifyProjectHeader("alpha", "Alpha", "")));
        Assert.AreEqual(0, WrittenBy(() => _ops.ModifyToDo("alpha", one, "Uno")).Length, "nothing to change, nothing written");
    }

    [TestMethod]
    [CoversNode("projects-store-item-files")]
    public void WhatIsNotKnownHere_StaysInTheFile()
    {
        var item = _ops.AddToDo("alpha", "One");
        File.WriteAllText(ItemFile(item), File.ReadAllText(ItemFile(item)).Replace("title: One\n", "title: One\nbudget: 3 hours\n"));
        var header = ProjectStore.HeaderPath(_project);
        File.WriteAllText(header, File.ReadAllText(header).Replace("{", "{ \"Colour\": { \"Hue\": 3 },").Replace("\"SchemaVersion\": 3", "\"SchemaVersion\": 9"));

        _ops.ProgressToDo("alpha", item);
        _ops.ModifyProjectHeader("alpha", "Alpha", "New");

        StringAssert.Contains(File.ReadAllText(ItemFile(item)), "budget: 3 hours");
        StringAssert.Contains(File.ReadAllText(header), "\"Hue\": 3");
        StringAssert.Contains(File.ReadAllText(header), "\"SchemaVersion\": 9", "a newer version's file stays its own");
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void Moves_KeepTheOrder_EvenOnceNoRoomIsLeftBetweenTwoItems()
    {
        var expected = Enumerable.Range(0, 4).Select(i => _ops.AddToDo("alpha", $"Item {i}")).ToList();

        for (var i = 0; i < 40; i++)
        {
            var moved = expected[^1];
            expected.RemoveAt(3);
            expected.Insert(1, moved);
            _ops.MoveToDo("alpha", moved, 1);
            CollectionAssert.AreEqual(expected, _ops.GetProjectInfo("alpha").Backlog.Select(item => item.Id).ToList(), $"move {i}");
        }
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void TheFolder_IsPassedOverByGit_UntilItsIgnoreFileIsTakenOut()
    {
        _ops.AddToDo("alpha", "One");
        var ignore = Path.Combine(_project, ".nf", ".gitignore");
        Assert.AreEqual("*\n", File.ReadAllText(ignore));

        File.Delete(ignore);
        _ops.AddToDo("alpha", "Two");

        Assert.IsFalse(File.Exists(ignore));
    }

    [TestMethod]
    [CoversNode("projects-store")]
    public void AnItem_IsDatedWhenAddedChangedAndClosed_AndOpenAgainOnceReopened()
    {
        var added = _clock.Now.UtcDateTime;
        var id = _ops.AddToDo("alpha", "One");
        _clock.Now += TimeSpan.FromHours(1);
        _ops.CancelToDo("alpha", id);

        var item = _ops.GetToDo("alpha", id)!;
        Assert.AreEqual(added, item.Created);
        Assert.AreEqual(_clock.Now.UtcDateTime, item.Changed);
        Assert.AreEqual(_clock.Now.UtcDateTime, item.Closed);

        _ops.SetToDoStatus("alpha", id, "NotStarted");
        Assert.IsNull(_ops.GetToDo("alpha", id)!.Closed);

        _ops.SetToDoStatus("alpha", id, "AwaitingFinalisation");
        Assert.IsNotNull(_ops.GetToDo("alpha", id)!.Closed, "the last status is the end of the work");
    }

    [TestMethod]
    [CoversNode("projects-history")]
    public void TheHistory_SaysWhatWhenAndWho()
    {
        var id = _ops.AddToDo("alpha", "One");
        _ops.ActingAs(ProjectActor.Agent, () => _ops.ProgressToDo("alpha", id));
        _ops.AssignToDo("alpha", id, BacklogAssignee.Agent);
        _ops.ModifyToDo("alpha", id, waitingOn: " Sam's sign-off ");
        _ops.RemoveToDo("alpha", id);

        var at = _clock.Now.UtcDateTime;
        CollectionAssert.AreEqual(new ProjectActivityEntry[]
        {
            new(at, ProjectActor.Person, ProjectChangeKind.ItemAdded, id, "One"),
            new(at, ProjectActor.Agent, ProjectChangeKind.ItemStatusSet, id, "One", "NotStarted", "AwaitingDesign"),
            new(at, ProjectActor.Person, ProjectChangeKind.ItemAssigned, id, "One", null, "agent"),
            new(at, ProjectActor.Person, ProjectChangeKind.ItemWaitingOn, id, "One", null, "Sam's sign-off"),
            new(at, ProjectActor.Person, ProjectChangeKind.ItemDeleted, id, "One"),
        }, _ops.GetActivity("alpha").ToArray());
    }

    [TestMethod]
    [CoversNode("projects-history")]
    public void APersonStillTyping_IsOneLineOfHistory_AndTheAssistantsEveryEditIsItsOwn()
    {
        _ops.ModifyProjectHeader("alpha", "A", "");
        _ops.ModifyProjectHeader("alpha", "Al", "");
        _clock.Now += TimeSpan.FromMinutes(11);
        _ops.ModifyProjectHeader("alpha", "Alp", "");
        Assert.AreEqual(2, _ops.GetActivity("alpha").Count);

        _ops.ActingAs(ProjectActor.Agent, () => { _ops.ModifyProjectHeader("alpha", "Alph", ""); return 0; });
        _ops.ActingAs(ProjectActor.Agent, () => { _ops.ModifyProjectHeader("alpha", "Alpha", ""); return 0; });
        Assert.AreEqual(4, _ops.GetActivity("alpha").Count);
    }

    [TestMethod]
    [CoversNode("projects-history")]
    public void AHistoryLineThatCannotBeRead_IsPassedOver_AndTheNextIsStillKept()
    {
        _ops.AddToDo("alpha", "One");
        File.AppendAllText(ProjectStore.HistoryPath(_project), "{\"Kind\":\"SomethingNewer\"}\n{\"At\":\"2026-");

        _ops.AddToDo("alpha", "Two");

        CollectionAssert.AreEqual(new[] { "One", "Two" }, _ops.GetActivity("alpha").Select(entry => entry.Title).ToArray());
        StringAssert.Contains(File.ReadAllText(ProjectStore.HistoryPath(_project)), "SomethingNewer");
    }

    [TestMethod]
    [CoversNode("projects-follow-files")]
    public void AnOpenPage_ShowsWhatIsChangedElsewhere_AndKeepsEditsNotSaved()
    {
        var one = _ops.AddToDo("alpha", "One");
        var two = _ops.AddToDo("alpha", "Two");
        var (page, changed) = OpenPage();
        var row = page.Backlog.Single(item => item.Id == one);
        page.SelectedItem = row;
        row.Description = "typed and not saved";

        var elsewhere = new ProjectOperations(_config);
        elsewhere.ModifyToDo("alpha", one, title: "Uno", description: "written elsewhere");
        elsewhere.ProgressToDo("alpha", one);
        elsewhere.RemoveToDo("alpha", two);
        var three = elsewhere.AddToDo("alpha", "Three");
        changed();

        CollectionAssert.AreEqual(new[] { one, three }, page.Backlog.Select(item => item.Id).ToArray());
        Assert.AreSame(row, page.SelectedItem);
        Assert.AreEqual("Uno", row.Title);
        Assert.AreEqual("AwaitingDesign", row.StatusKey);
        Assert.AreEqual("typed and not saved", row.Description);
        Assert.IsTrue(row.HasUnsavedChanges);
        Assert.AreEqual(1, _ops.GetActivity("alpha").Count(entry => entry.Kind == ProjectChangeKind.ItemStatusSet), "shown, not saved a second time");

        page.SaveItemCommand.Execute(null);
        Assert.IsFalse(row.HasUnsavedChanges);
        Assert.AreEqual("typed and not saved", _ops.GetToDo("alpha", one)!.Description);
    }

    [TestMethod]
    [CoversNode("projects-follow-files")]
    public void AnItemDeletedElsewhereWhileBeingEdited_IsPutBackWhenSaved()
    {
        var one = _ops.AddToDo("alpha", "One");
        var (page, changed) = OpenPage();
        var row = page.Backlog.Single();
        row.Description = "typed and not saved";

        new ProjectOperations(_config).RemoveToDo("alpha", one);
        changed();
        Assert.AreSame(row, page.Backlog.Single());

        page.SelectedItem = row;
        page.SaveItemCommand.Execute(null);
        Assert.IsFalse(row.HasUnsavedChanges);
        Assert.AreEqual("typed and not saved", _ops.GetToDo("alpha", one)!.Description);
    }

    /// <summary>The project's page, and what tells it that its files changed.</summary>
    private (ProjectDetailViewModel Page, Action Changed) OpenPage()
    {
        Action<FolderChange>? watching = null;
        var shell = Substitute.For<IShellServices>();
        shell.WatchFolder(Arg.Any<string>(), Arg.Do<Action<FolderChange>>(seen => watching = seen)).Returns(Substitute.For<IDisposable>());
        var page = new ProjectDetailViewModel(_ops, _config, "alpha", shell);
        return (page, () => watching!(default!));
    }
}
