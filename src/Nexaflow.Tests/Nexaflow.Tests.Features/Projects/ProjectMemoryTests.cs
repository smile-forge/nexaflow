using System.IO;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Projects;

/// <summary>What a project remembers: the notes' files, how they are linked, what the assistant's tools make of them, and what a
/// conversation suggests. Each test works in its own temp folder.</summary>
[TestClass]
public class ProjectMemoryTests
{
    private ProjectsConfig _config = null!;
    private ProjectOperations _ops = null!;
    private ProjectPreferences _preferences = null!;
    private string _project = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        var root = TestTemp.CreateSubdirectory("proj-memory-").FullName;
        _config  = new ProjectsConfig { EnableProjects = true, ProjectDirectory = Directory.CreateDirectory(Path.Combine(root, "projects")).FullName };
        _ops     = new ProjectOperations(_config);
        _project = Directory.CreateDirectory(Path.Combine(_config.ProjectDirectory, "alpha")).FullName;
        var local = Substitute.For<IWorkspaceLocalData>();
        local.FolderFor(Arg.Any<string>()).Returns(call => Path.Combine(root, "local", call.Arg<string>()));
        _preferences = new ProjectPreferences(local);
    }

    private ProjectMemory Memory(string folder = "alpha") => new(_ops, folder, _preferences);

    private ProjectDetailViewModel Page(string folder = "alpha", IShellServices? shell = null, IAIService? ai = null) =>
        new(_ops, _config, folder, shell, ai, preferences: _preferences);

    private static ProjectNote Note(NoteGroup group, string title, string text = "Text.", string topic = "", params string[] about) =>
        new() { Group = group, Title = title, Text = text, Topic = topic, About = about };

    private static Task<ToolResult> Call(ProjectDetailViewModel page, string tool, JsonObject? args = null) =>
        page.GetClientTools().Single(one => one.Name == tool).InvokeAsync(args ?? [], CancellationToken.None);

    [TestMethod]
    [CoversNode("projects-memory-store")]
    public void ANote_ReadsBackAsKept_AndWhatIsNotKnownOfItStays()
    {
        var kept = Memory().Add(Note(NoteGroup.Decision, "Use: SQLite", "Because.\n\n---\nIt is one file.", "Storage", "file:a b.md", "item:x"));
        var path = Path.Combine(ProjectStore.MemoryFolderOf(_project), $"{kept.Id}.md");
        File.WriteAllText(path, File.ReadAllText(path).Replace("group: decision\n", "group: decision\nweight: 3\n"));

        var read = Memory().Read().Notes.Single();
        Assert.AreEqual(("Use: SQLite", "Because.\n\n---\nIt is one file.", "Storage", NoteGroup.Decision), (read.Title, read.Text, read.Topic, read.Group));
        CollectionAssert.AreEqual(new[] { "file:a b.md", "item:x" }, read.About.ToArray());

        read.Title = "Use SQLite";
        Memory().Save(read);
        StringAssert.Contains(File.ReadAllText(path), "weight: 3");
    }

    [TestMethod]
    [CoversNode("projects-memory-store")]
    public void ANoteThatCannotBeRead_IsNamed_AndCostsNoOther()
    {
        var bad = Memory().Add(Note(NoteGroup.Background, "One"));
        Memory().Add(Note(NoteGroup.Background, "Two"));
        File.WriteAllText(Path.Combine(ProjectStore.MemoryFolderOf(_project), $"{bad.Id}.md"), "cut short");

        var page = Page();

        Assert.AreEqual("Two", page.Memory.Rows.Single().Title);
        StringAssert.Contains(page.Memory.UnreadableText, $"{bad.Id}.md");
        Assert.IsFalse(page.IsReadOnly, "the project itself is sound");
    }

    [TestMethod]
    [CoversNode("projects-memory-store")]
    public void ANoteReplaced_IsKeptPointingAtTheNew_AndHoldsAgainOnceThatIsDeleted()
    {
        var old = Memory().Add(Note(NoteGroup.Decision, "Old"));
        var next = Memory().Add(Note(NoteGroup.Decision, "New"), replaces: old.Id);

        Assert.AreEqual(next.Id, Memory().Find(old.Id)!.ReplacedBy);
        Assert.ThrowsExactly<ArgumentException>(() => Memory().Add(Note(NoteGroup.Decision, "Other"), replaces: old.Id));
        var line = _ops.GetActivity("alpha")[^1];
        Assert.AreEqual((ProjectChangeKind.NoteReplaced, "New", "Old"), (line.Kind, line.Title, line.From));

        Memory().Delete(next.Id);
        Assert.IsNull(Memory().Find(old.Id)!.ReplacedBy);
    }

    [TestMethod]
    [CoversNode("projects-memory-store")]
    public void APreference_IsInEveryProject_AndInNoProjectsFilesOrHistory()
    {
        Directory.CreateDirectory(Path.Combine(_config.ProjectDirectory, "beta"));
        Memory().Add(Note(NoteGroup.Preference, "Short answers"));
        Memory().Add(Note(NoteGroup.Rule, "Tests first"));

        CollectionAssert.AreEqual(new[] { "Short answers" }, Memory("beta").Read().Notes.Select(note => note.Title).ToArray());
        CollectionAssert.AreEqual(new[] { "Tests first" }, _ops.GetActivity("alpha").Select(entry => entry.Title).ToArray());

        var context = Page("beta").GetContext();
        StringAssert.Contains(context, "Short answers: Text.");
        Assert.IsFalse(context.Contains("Tests first"), "another project's rule");
        StringAssert.Contains(Page().GetContext(), "Tests first: Text.", "told without being looked up");
    }

    [TestMethod]
    [CoversNode("projects-ai-act-recall")]
    [CoversNode("projects-memory-graph")]
    [CoversNode("projects-memory-links")]
    public async Task WhatIsRemembered_IsRecalledByWordGroupAndLink()
    {
        var item = _ops.AddToDo("alpha", "Pick a store");
        File.WriteAllText(Path.Combine(_project, "notes.txt"), "");
        var page = Page();

        var kept = await Call(page, "remember", new() { ["group"] = "decision", ["title"] = "Use SQLite", ["text"] = "One file, no server.", ["topic"] = "Storage", ["about"] = "Pick a store; notes.txt" });
        Assert.IsFalse(kept.IsError, kept.ModelText);
        await Call(page, "remember", new() { ["group"] = "people", ["title"] = "Sam", ["text"] = "Signs off the budget." });

        StringAssert.Contains((await Call(page, "recall")).ModelText, "Storage / Use SQLite");
        StringAssert.Contains((await Call(page, "recall", new() { ["query"] = "server FILE" })).ModelText, "One file, no server.");
        Assert.IsFalse((await Call(page, "recall", new() { ["query"] = "budget", ["group"] = "decision" })).ModelText.Contains("Sam\n"));
        var linked = (await Call(page, "recall", new() { ["about"] = item.ToString() })).ModelText;
        StringAssert.Contains(linked, "Use SQLite");
        Assert.IsFalse(linked.Contains("Sam"));
        Assert.AreEqual(ProjectActor.Agent, _ops.GetActivity("alpha")[^1].By);

        var note = page.Memory.Rows.Single(row => row.Title == "Use SQLite");
        page.Memory.Selected = note;
        CollectionAssert.AreEquivalent(new[] { "Pick a store", "notes.txt" }, page.Memory.Related.Select(thing => thing.Title).ToArray());
        page.Memory.OpenRelatedCommand.Execute(page.Memory.Related.Single(thing => thing.Title == "Pick a store"));
        Assert.AreEqual(item, page.SelectedItem?.Id);
    }

    [TestMethod]
    [CoversNode("projects-ai-act-set-rule")]
    public async Task WhatSteersTheAssistant_IsSetOnlyByTheToolThatAsks()
    {
        var page = Page();
        Memory().Add(Note(NoteGroup.Rule, "Tests first"));

        Assert.IsTrue((await Call(page, "remember", new() { ["group"] = "rule", ["title"] = "x", ["text"] = "y" })).IsError);
        Assert.IsTrue((await Call(page, "remember", new() { ["group"] = "decision", ["title"] = "x", ["text"] = "y", ["replaces"] = "Tests first" })).IsError);
        Assert.IsTrue((await Call(page, "remember", new() { ["group"] = "decision", ["title"] = "x", ["text"] = "y", ["about"] = "../../secret.txt" })).IsError);
        Assert.AreEqual(1, Memory().Read().Notes.Count);

        Assert.AreEqual(ToolSafety.RequiresApproval, page.GetClientTools().Single(tool => tool.Name == "set_rule").Safety);
        Assert.IsFalse((await Call(page, "set_rule", new() { ["kind"] = "rule", ["title"] = "Tests beside", ["text"] = "y", ["replaces"] = "Tests first" })).IsError);
        Assert.IsFalse(page.GetContext().Contains("Tests first"), "a rule replaced is not followed");
    }

    [TestMethod]
    [CoversNode("projects-memory-notes")]
    public void TheMemoryTab_WritesANoteWhenItIsSaved_AndKeepsItsEditsWhenTheFilesChange()
    {
        var page   = Page();
        var memory = page.Memory;
        memory.Filter = memory.Filters.Single(filter => filter.Group == NoteGroup.Question);
        memory.NewNoteCommand.Execute(null);
        Assert.AreEqual(NoteGroup.Question, memory.Selected!.Group);
        Assert.IsFalse(memory.SaveNoteCommand.CanExecute(null), "it needs a title");
        Assert.AreEqual(0, Memory().Read().Notes.Count);

        memory.Selected.Title = "Which licence?";
        memory.SaveNoteCommand.Execute(null);
        var saved = Memory().Read().Notes.Single();
        Assert.IsFalse(memory.Selected!.HasUnsavedChanges);

        memory.Selected.TextDocument.Load("typed");
        saved.Title = "Which licence, and why?";
        Memory().Save(saved);
        memory.Refresh();
        Assert.AreEqual("Which licence, and why?", memory.Selected!.Title);
        Assert.AreEqual("typed", memory.Selected.TextDocument.ToString());
        Assert.IsTrue(memory.Selected.HasUnsavedChanges);
    }

    [TestMethod]
    [CoversNode("projects-overview-suggestions")]
    public async Task ADecisionOfAConversation_IsSuggestedOnce_AndKeptOnlyWhenThePersonSaysSo()
    {
        var item = _ops.AddToDo("alpha", "One");
        var talk = new ConversationRecord { Title = "Plan: One", Origin = ProjectConversations.OriginOf(_ops.GetProjectId("alpha"), item) };
        var ai   = Substitute.For<IAIService>();
        ai.LoadConversationsAsync().Returns(_ => Task.FromResult<IEnumerable<ConversationRecord>>([talk]));
        ai.LoadConversationArtifactAsync(talk.Id, "analysis").Returns("""{ "KeyDecisionPoints": [ "Start with the reader", "Leave the writer" ] }""");
        var page = Page(ai: ai);
        await page.Overview.ShowConversationsAsync();
        Assert.AreEqual(2, page.Overview.Suggestions.Count);

        page.Overview.KeepSuggestionCommand.Execute(page.Overview.Suggestions[0]);
        page.Overview.DismissSuggestionCommand.Execute(page.Overview.Suggestions[0]);

        var note = Memory().Read().Notes.Single();
        Assert.AreEqual(("Start with the reader", NoteGroup.Decision, talk.Id), (note.Title, note.Group, note.Conversation));
        CollectionAssert.AreEqual(new[] { $"item:{item:D}" }, note.About.ToArray());
        await page.Overview.ShowConversationsAsync();
        Assert.IsFalse(page.Overview.HasSuggestions, "answered, so not asked again");
    }
}
