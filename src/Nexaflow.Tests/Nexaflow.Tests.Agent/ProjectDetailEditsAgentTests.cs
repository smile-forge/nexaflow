using System.Text.Json.Nodes;

using Avalonia.Controls;

using Nexaflow.Features.Common;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent writing a project from its page - its header, completion criteria and backlog - beside the person doing the same with the
/// page's own controls. Each test opens the page twice, over two projects folders of the test's own that start the same: the person
/// works one by hand, the assistant the other by tool, and the two pages, and the two projects as saved, end up the same. Each tool
/// changes the project's files, so each is put to the person first, and a declined call changes nothing.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("projects-ai-act")]
public class ProjectDetailEditsAgentTests
{
    private static ProjectDetailViewModel Model(OpenedPage page) => (ProjectDetailViewModel)page.ViewModel;

    private static async Task<(OpenedPage Hand, OpenedPage Agent, ProjectsConfig HandConfig, ProjectsConfig AgentConfig)> TwoPagesAsync(
        DoubledShell? handShell = null, DoubledShell? agentShell = null, Action<ProjectsConfig>? prepare = null, string folder = ProjectFixture.Folder,
        int tab = ProjectDetailViewModel.BacklogTab)
    {
        var (handConfig, agentConfig) = (ProjectFixture.Create(), ProjectFixture.Create());
        prepare?.Invoke(handConfig);
        prepare?.Invoke(agentConfig);
        var byHand  = await OpenedPage.OpenAsync(PageSamples.ProjectPageOver(handConfig, handShell, folder));
        var byAgent = await OpenedPage.OpenAsync(PageSamples.ProjectPageOver(agentConfig, agentShell, folder));
        foreach (var page in new[] { byHand, byAgent })
        {
            Model(page).SelectedTabIndex = tab;
            page.Settle();
        }
        return (byHand, byAgent, handConfig, agentConfig);
    }

    /// <summary>What the page shows of the project: its header, criteria and backlog, with nothing of the ids that tell two projects apart.</summary>
    private static string Shown(ProjectDetailViewModel model) => string.Join("\n", new[] { model.ProjectName, model.Description }
        .Concat(model.CompletionCriteria.Select(c => $"[{c.Status}] {c.Text}"))
        .Concat(model.Backlog.Select(b => $"{b.Title}|{b.StatusKey}|{b.Assignee}|{b.WaitingOn}|{b.Description}")));

    /// <summary>What the project's file says, in the same form.</summary>
    private static string Saved(ProjectsConfig config, string folder = ProjectFixture.Folder)
    {
        var info = new ProjectOperations(config).GetProjectInfo(folder);
        return string.Join("\n", new[] { info.Name, info.Description }
            .Concat(info.CompletionCriteria.Select(c => $"[{c.Status}] {c.Text}"))
            .Concat(info.Backlog.Select(b => $"{b.Title}|{b.StatusKey}|{b.Assignee}|{b.WaitingOn}|{b.Description}")));
    }

    private static void SameProject(OpenedPage byHand, ProjectsConfig handConfig, OpenedPage byAgent, ProjectsConfig agentConfig, string folder = ProjectFixture.Folder)
    {
        Assert.AreEqual(Shown(Model(byHand)), Shown(Model(byAgent)), "the two pages show the same project");
        Assert.AreEqual(Saved(handConfig, folder), Saved(agentConfig, folder), "and the two files say the same");
        Assert.AreEqual(Shown(Model(byAgent)), Saved(agentConfig, folder), "what the page shows is what was saved");
        Assert.AreEqual(byHand.Context, byAgent.Context);
    }

    private static BacklogItemViewModel Item(OpenedPage page, string title) => Model(page).Backlog.Single(item => item.Title == title);

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/add_backlog_item")]
    [AgentCovers("action:Projects/Projects_Detail_AddTodo")]
    [CoversNode("projects-ai-act-add-backlog-item")]
    public void AddBacklogItem_AddsTheItemAsTheNewItemBoxDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;

        byHand.TypeInto("Projects_Detail_NewTodoTitle", "Paint the gate");
        byHand.Press("Projects_Detail_AddTodo");
        await byAgent.AskedFirstAsync("add_backlog_item", new JsonObject { ["title"] = "Paint the gate" }, () => Model(byAgent).Backlog.Count == 2);

        Assert.AreEqual(3, Model(byAgent).Backlog.Count);
        Assert.AreEqual("Paint the gate", Model(byAgent).SelectedItem?.Title, "the new item is the one selected, as when it is added by hand");
        Assert.AreEqual(Model(byHand).SelectedItem?.Title, Model(byAgent).SelectedItem?.Title);
        SameProject(byHand, handConfig, byAgent, agentConfig);

        var detailed = await byAgent.CalledAsync("add_backlog_item", new JsonObject { ["title"] = "Mend the fence", ["description"] = "The north side." });
        StringAssert.Contains(detailed.AnswerToStep(0), "Mend the fence");
        Assert.AreEqual("The north side.", Item(byAgent, "Mend the fence").Description);
        Assert.AreEqual(Shown(Model(byAgent)), Saved(agentConfig), "the detail is saved with the item");

        var nameless = await byAgent.CalledAsync("add_backlog_item", new JsonObject { ["title"] = " " });
        StringAssert.Contains(nameless.AnswerToStep(0), "No 'title'");
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/edit_backlog_item")]
    [AgentCovers("tool:ProjectDetail/read_project_history")]
    [AgentCovers("action:Projects/Projects_Detail_SaveItem")]
    [AgentCovers("action:Projects/Projects_Detail_Assignee")]
    [AgentCovers("action:Projects/Projects_Detail_WaitingOn")]
    [CoversNode("projects-ai-act-edit-backlog-item")]
    [CoversNode("projects-ai-act-read-project-history")]
    public void EditBacklogItem_SavesTheItemAsItsSaveButtonDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;

        var legend = Item(byHand, "Draw the legend");
        byHand.Pick("Projects_Detail_Backlog", legend);
        // The title and detail boxes carry no id of their own; what they bind to is what is written, and the Save button saves it.
        legend.Title = "Draw the key";
        legend.Description = "Colours and shapes.";
        byHand.Settle();
        byHand.Press("Projects_Detail_SaveItem");
        var arguments = new JsonObject { ["item"] = "Draw the legend", ["title"] = "Draw the key", ["description"] = "Colours and shapes." };
        await byAgent.AskedFirstAsync("edit_backlog_item", arguments, () => Saved(agentConfig).Contains("Draw the legend"));

        Assert.IsFalse(Item(byAgent, "Draw the key").HasUnsavedChanges);
        Assert.AreEqual("Draw the key", Model(byAgent).SelectedItem?.Title, "the item edited is the one shown");
        SameProject(byHand, handConfig, byAgent, agentConfig);

        byHand.Named<ComboBox>("Projects_Detail_Assignee").SelectedItem = BacklogAssignee.Agent;
        byHand.Named<TextBox>("Projects_Detail_WaitingOn").Text = "the client's colours";
        byHand.Settle();
        byHand.Press("Projects_Detail_SaveItem");
        arguments = new JsonObject { ["item"] = "Draw the key", ["assignee"] = "agent", ["waiting_on"] = "the client's colours" };
        await byAgent.AskedFirstAsync("edit_backlog_item", arguments, () => !Saved(agentConfig).Contains("the client's colours"));
        SameProject(byHand, handConfig, byAgent, agentConfig);
        Assert.AreEqual(BacklogAssignee.Agent, Item(byAgent, "Draw the key").Assignee);

        var whose = await byAgent.CalledAsync("edit_backlog_item", new JsonObject { ["item"] = "Draw the key", ["assignee"] = "me" });
        StringAssert.Contains(whose.AnswerToStep(0), "must be user, agent or nobody");

        var history = await byAgent.CalledAsync("read_project_history");
        StringAssert.Contains(history.AnswerToStep(0), "agent: assigned 'Draw the key' to agent");

        var nothing = await byAgent.CalledAsync("edit_backlog_item", new JsonObject { ["item"] = "Draw the key" });
        StringAssert.Contains(nothing.AnswerToStep(0), "Nothing to change");
        var nobody = await byAgent.CalledAsync("edit_backlog_item", new JsonObject { ["item"] = "Paint the gate", ["title"] = "x" });
        StringAssert.Contains(nobody.AnswerToStep(0), "No backlog item matching 'Paint the gate'");
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/set_backlog_item_status")]
    [AgentCovers("action:Projects/Projects_Detail_StatusCombo")]
    [CoversNode("projects-ai-act-set-backlog-item-status")]
    public void SetBacklogItemStatus_SetsTheStatusAsTheStatusBoxDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;

        byHand.Pick("Projects_Detail_Backlog", Item(byHand, "Draw the legend"));
        byHand.Named<ComboBox>("Projects_Detail_StatusCombo").SelectedItem = Model(byHand).Config.BacklogStatuses.Single(status => status.Key == "AwaitingImplementation");
        byHand.Settle();
        var arguments = new JsonObject { ["item"] = "Draw the legend", ["status"] = "Awaiting Implementation" };
        await byAgent.AskedFirstAsync("set_backlog_item_status", arguments, () => Item(byAgent, "Draw the legend").StatusKey == "NotStarted");

        Assert.AreEqual("AwaitingImplementation", Item(byAgent, "Draw the legend").StatusKey);
        SameProject(byHand, handConfig, byAgent, agentConfig);

        var byKey = await byAgent.CalledAsync("set_backlog_item_status", new JsonObject { ["item"] = "Survey the sites", ["status"] = "cancelled" });
        Assert.AreEqual("Cancelled", Item(byAgent, "Survey the sites").StatusKey, "a status is named by its key or its label, in any case");
        StringAssert.Contains(byKey.AnswerToStep(0), "Cancelled");

        var wrong = await byAgent.CalledAsync("set_backlog_item_status", new JsonObject { ["item"] = "Survey the sites", ["status"] = "Sideways" });
        StringAssert.Contains(wrong.AnswerToStep(0), "No status 'Sideways'");
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/progress_backlog_item")]
    [AgentCovers("action:Projects/Projects_Detail_Progress")]
    [AgentCovers("action:Projects/Projects_Detail_RowProgress")]
    [CoversNode("projects-ai-act-progress-backlog-item")]
    public void ProgressBacklogItem_StepsTheItemOnAsItsProgressButtonsDo_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;

        byHand.Pick("Projects_Detail_Backlog", Item(byHand, "Draw the legend"));
        byHand.Press("Projects_Detail_Progress");
        byHand.PressOnRow("Projects_Detail_RowProgress", row => row is BacklogItemViewModel item && item.Title == "Survey the sites");
        await byAgent.AskedFirstAsync("progress_backlog_item", new JsonObject { ["item"] = "Draw the legend" }, () => Item(byAgent, "Draw the legend").StatusKey == "NotStarted");
        var second = await byAgent.CalledAsync("progress_backlog_item", new JsonObject { ["item"] = "Survey the sites" });

        second.AssertCalledOnce("progress_backlog_item");
        Assert.AreEqual(1, second.Approver.BatchRequests);
        Assert.AreEqual("AwaitingDesign", Item(byAgent, "Draw the legend").StatusKey);
        SameProject(byHand, handConfig, byAgent, agentConfig);

        var end = await byAgent.CalledAsync("set_backlog_item_status", new JsonObject { ["item"] = "Draw the legend", ["status"] = "Cancelled" });
        var stuck = await byAgent.CalledAsync("progress_backlog_item", new JsonObject { ["item"] = "Draw the legend" });
        StringAssert.Contains(stuck.AnswerToStep(0), "has no next status");
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/delete_backlog_item")]
    [AgentCovers("action:Projects/Projects_Detail_DeleteTodo")]
    [CoversNode("projects-ai-act-delete-backlog-item")]
    public void DeleteBacklogItem_DeletesTheItemAsItsDeleteButtonDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        DoubledShell handShell = new(), agentShell = new();
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync(handShell, agentShell);
        using var _ = byHand;
        using var __ = byAgent;

        byHand.Pick("Projects_Detail_Backlog", Item(byHand, "Draw the legend"));
        byHand.Press("Projects_Detail_DeleteTodo");
        await byHand.SettleUntilAsync(() => Model(byHand).Backlog.Count == 1, "the item is deleted");
        await byAgent.AskedFirstAsync("delete_backlog_item", new JsonObject { ["item"] = "Draw the legend" }, () => Model(byAgent).Backlog.Count == 2);

        Assert.AreEqual(1, Model(byAgent).Backlog.Count);
        Assert.AreEqual(1, handShell.Questions.Count, "the button asks the person");
        Assert.AreEqual(0, agentShell.Questions.Count, "the tool has already asked, as every tool of the page does");
        SameProject(byHand, handConfig, byAgent, agentConfig);
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/add_completion_criterion")]
    [AgentCovers("tool:ProjectDetail/edit_completion_criterion")]
    [AgentCovers("tool:ProjectDetail/remove_completion_criterion")]
    [AgentCovers("action:Projects/Projects_Detail_AddCriterion")]
    [AgentCovers("action:Projects/Projects_Detail_RemoveCriterion")]
    [CoversNode("projects-ai-act-add-completion-criterion")]
    [CoversNode("projects-ai-act-edit-completion-criterion")]
    [CoversNode("projects-ai-act-remove-completion-criterion")]
    public void TheCompletionCriteria_AreAddedEditedAndRemovedAsTheirListDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;
        Model(byHand).SelectedTabIndex = ProjectDetailViewModel.DetailsTab;
        byHand.Settle();

        byHand.Press("Projects_Detail_AddCriterion");
        // A criterion's boxes carry no id of their own; what they bind to is what is written.
        Model(byHand).CompletionCriteria[^1].Text = "Gates are labelled";
        await byAgent.AskedFirstAsync("add_completion_criterion", new JsonObject { ["text"] = "Gates are labelled" }, () => Model(byAgent).CompletionCriteria.Count == 1);
        SameProject(byHand, handConfig, byAgent, agentConfig);

        Model(byHand).CompletionCriteria[1].Status = CompletionStatus.Done;
        Model(byHand).CompletionCriteria[1].Text = "Every gate is labelled";
        var edit = new JsonObject { ["criterion"] = "2", ["text"] = "Every gate is labelled", ["status"] = "done" };
        await byAgent.AskedFirstAsync("edit_completion_criterion", edit, () => Model(byAgent).CompletionCriteria[1].Status == CompletionStatus.Should);
        SameProject(byHand, handConfig, byAgent, agentConfig);
        Assert.AreEqual(CompletionStatus.Done, Model(byAgent).CompletionCriteria[1].Status);

        byHand.PressOnRow("Projects_Detail_RemoveCriterion", row => row is CompletionCriterionViewModel c && c.Text == "Every gate is labelled");
        await byAgent.AskedFirstAsync("remove_completion_criterion", new JsonObject { ["criterion"] = "Every gate" }, () => Model(byAgent).CompletionCriteria.Count == 2);
        Assert.AreEqual(1, Model(byAgent).CompletionCriteria.Count);
        SameProject(byHand, handConfig, byAgent, agentConfig);

        var nobody = await byAgent.CalledAsync("remove_completion_criterion", new JsonObject { ["criterion"] = "9" });
        StringAssert.Contains(nobody.AnswerToStep(0), "No completion criterion matching '9'");
        var wrong = await byAgent.CalledAsync("add_completion_criterion", new JsonObject { ["text"] = "x", ["status"] = "maybe" });
        StringAssert.Contains(wrong.AnswerToStep(0), "should, shouldnt, done or faulted");
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/edit_project_details")]
    [CoversNode("projects-ai-act-edit-project-details")]
    public void EditProjectDetails_WritesTheHeaderAsTheDetailsBoxesDo_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;

        // The name and description boxes carry no id of their own; what they bind to is what is written, and is saved with the project.
        Model(byHand).ProjectName = "Atlas II";
        Model(byHand).Description = "Maps the whole estate.";
        byHand.Settle();
        var arguments = new JsonObject { ["name"] = "Atlas II", ["description"] = "Maps the whole estate." };
        await byAgent.AskedFirstAsync("edit_project_details", arguments, () => Model(byAgent).ProjectName == "Atlas");

        Assert.AreEqual("Atlas II", Model(byAgent).ProjectName);
        SameProject(byHand, handConfig, byAgent, agentConfig);
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/upgrade_project")]
    [AgentCovers("action:Projects/Projects_Detail_Upgrade")]
    [CoversNode("projects-ai-act-upgrade-project")]
    public void UpgradeProject_BringsTheFileUpToDateAsTheUpgradeButtonDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        // The person who leaves an old project as it is when the page offers to upgrade it.
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync(
            new DoubledShell { Confirms = false }, new DoubledShell { Confirms = false }, Legacy, "legacy");
        using var _ = byHand;
        using var __ = byAgent;
        Assert.IsTrue(Model(byAgent).NeedsUpgrade);
        Assert.IsTrue(Model(byAgent).IsReadOnly);

        var locked = await byAgent.CalledAsync("add_backlog_item", new JsonObject { ["title"] = "Paint the gate" });
        StringAssert.Contains(locked.AnswerToStep(0), "read-only until it is upgraded");

        byHand.Press("Projects_Detail_Upgrade");
        await byAgent.AskedFirstAsync("upgrade_project", null, () => Model(byAgent).NeedsUpgrade);

        Assert.IsFalse(Model(byAgent).NeedsUpgrade);
        Assert.IsFalse(Model(byAgent).IsReadOnly);
        Assert.AreEqual(Model(byHand).NeedsUpgrade, Model(byAgent).NeedsUpgrade);
        SameProject(byHand, handConfig, byAgent, agentConfig, "legacy");
        StringAssert.Contains(File.ReadAllText(Path.Combine(agentConfig.ProjectDirectory, "legacy", ".nf", "project.json")), "\"SchemaVersion\": 3");

        var again = await byAgent.CalledAsync("upgrade_project");
        StringAssert.Contains(again.AnswerToStep(0), "already in the current format");

        static void Legacy(ProjectsConfig config)
        {
            var folder = Directory.CreateDirectory(Path.Combine(config.ProjectDirectory, "legacy")).FullName;
            File.WriteAllText(Path.Combine(folder, ".project"), """{ "name": "Legacy", "description": "Saved long ago.", "objectives": ["Ship it"] }""");
        }
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/show_backlog_item")]
    [AgentCovers("tool:ProjectDetail/read_project_conversations")]
    [AgentCovers("tool:ProjectDetail/open_project_conversation")]
    [AgentCovers("action:Projects/Projects_Overview_OpenItem")]
    [AgentCovers("action:Projects/Projects_Overview_OpenConversation")]
    [CoversNode("projects-ai-act-read-project-conversations")]
    [CoversNode("projects-ai-act-open-project-conversation")]
    [CoversNode("projects-ai-act-show-backlog-item")]
    public void TheOverviewsItemsAndConversations_AreOpenedAsItsRowsDo() => UiTurns.OnUi(async () =>
    {
        const string item = "Draw the legend";
        var (handShell, agentShell) = (new DoubledShell(), new DoubledShell());
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync(handShell, agentShell, config =>
        {
            var ops = new ProjectOperations(config);
            ops.ProgressToDo(ProjectFixture.Folder, ops.GetProjectInfo(ProjectFixture.Folder).Backlog.Single(i => i.Title == item).Id);
        }, tab: ProjectDetailViewModel.OverviewTab);
        using var _ = byHand;
        using var __ = byAgent;
        var handTalk  = await PlannedAsync(byHand, handConfig);
        var agentTalk = await PlannedAsync(byAgent, agentConfig);

        byHand.Press("Projects_Overview_OpenConversation");
        var read = await byAgent.CalledAsync("read_project_conversations");
        StringAssert.Contains(read.AnswerToStep(0), "Agreed what it shows.");
        StringAssert.Contains(read.AnswerToStep(0), "Use four colours");
        await byAgent.CalledAsync("open_project_conversation", new JsonObject { ["conversation"] = "Plan the legend" });
        CollectionAssert.AreEqual(new[] { "Conversation" }, handShell.Opened);
        CollectionAssert.AreEqual(handShell.Opened, agentShell.Opened);
        Assert.AreEqual(handTalk, handShell.OpenedWith.Single()!["conversationId"]);
        Assert.AreEqual(agentTalk, agentShell.OpenedWith.Single()!["conversationId"]);

        byHand.Press("Projects_Overview_OpenItem");
        await byAgent.CalledAsync("show_backlog_item", new JsonObject { ["item"] = item });
        foreach (var page in new[] { byHand, byAgent })
        {
            Assert.AreEqual(ProjectDetailViewModel.BacklogTab, Model(page).SelectedTabIndex);
            Assert.AreEqual(item, Model(page).SelectedItem?.Title);
        }

        static async Task<string> PlannedAsync(OpenedPage page, ProjectsConfig config)
        {
            var ops = new ProjectOperations(config);
            var talk = new ConversationRecord
            {
                Title  = "Plan the legend",
                Origin = ProjectConversations.OriginOf(ops.GetProjectId(ProjectFixture.Folder), Item(page, item).Id),
            };
            await page.Runtime.Assistant.SaveConversationAsync(talk);
            await page.Runtime.Assistant.SaveConversationArtifactAsync(
                talk.Id, "analysis", """{ "Summary": "Agreed what it shows.", "KeyDecisionPoints": [ "Use four colours" ] }""");
            await page.SettleUntilAsync(() => Model(page).Overview.Conversations.Count == 1, "a conversation just summarised is listed");
            page.Settle();
            return talk.Id;
        }
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/recall")]
    [AgentCovers("tool:ProjectDetail/remember")]
    [AgentCovers("tool:ProjectDetail/set_rule")]
    [AgentCovers("action:Projects/Projects_Memory_New")]
    [AgentCovers("action:Projects/Projects_Memory_Title")]
    [AgentCovers("action:Projects/Projects_Memory_Topic")]
    [AgentCovers("action:Projects/Projects_Memory_Group")]
    [AgentCovers("action:Projects/Projects_Memory_Save")]
    [CoversNode("projects-ai-act-recall")]
    [CoversNode("projects-ai-act-remember")]
    [CoversNode("projects-ai-act-set-rule")]
    public void WhatIsRemembered_IsTheNoteTheMemoryTabSaves_AndARuleIsSetOnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync(tab: ProjectDetailViewModel.MemoryTab);
        using var _ = byHand;
        using var __ = byAgent;

        ByHand(NoteGroup.Decision, "Four colours", "Colour-blind safe.", "Legend");
        await byAgent.CalledAsync("remember", new JsonObject { ["group"] = "decision", ["title"] = "Four colours", ["text"] = "Colour-blind safe.", ["topic"] = "Legend" });
        ByHand(NoteGroup.Rule, "Metric units", "Always.", "");
        await byAgent.AskedFirstAsync("set_rule", new JsonObject { ["kind"] = "rule", ["title"] = "Metric units", ["text"] = "Always." }, () => Notes(agentConfig).Length == 1);

        Assert.AreEqual(2, Notes(handConfig).Length);
        CollectionAssert.AreEqual(Notes(handConfig), Notes(agentConfig));
        CollectionAssert.AreEqual(Model(byHand).Memory.Rows.Select(row => row.Title).ToArray(), Model(byAgent).Memory.Rows.Select(row => row.Title).ToArray());
        StringAssert.Contains(byAgent.Context, "Metric units: Always.");
        var recalled = await byAgent.CalledAsync("recall", new JsonObject { ["query"] = "colour" });
        StringAssert.Contains(recalled.AnswerToStep(0), "Colour-blind safe.");

        void ByHand(NoteGroup group, string title, string text, string topic)
        {
            byHand.Press("Projects_Memory_New");
            byHand.Settle();
            byHand.TypeInto("Projects_Memory_Title", title);
            byHand.TypeInto("Projects_Memory_Topic", topic);
            byHand.Named<ComboBox>("Projects_Memory_Group").SelectedItem = group;
            Model(byHand).Memory.Selected!.TextDocument.Load(text);   // the text surface carries no id of its own
            byHand.Settle();
            byHand.Press("Projects_Memory_Save");
            byHand.Settle();
        }

        static string[] Notes(ProjectsConfig config) =>
            [.. new ProjectMemory(new ProjectOperations(config), ProjectFixture.Folder).Read().Notes.Select(note => $"{note.Group}|{note.Topic}|{note.Title}|{note.Text}").Order()];
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/read_plan")]
    [AgentCovers("tool:ProjectDetail/write_plan")]
    [AgentCovers("action:Projects/Projects_Plans_New")]
    [AgentCovers("action:Projects/Projects_Plans_Title")]
    [AgentCovers("action:Projects/Projects_Plans_Save")]
    [AgentCovers("action:Projects/Projects_Plans_OpenItem")]
    [CoversNode("projects-ai-act-read-plan")]
    [CoversNode("projects-ai-act-write-plan")]
    public void APlanWritten_IsTheDraftThePlansTabSaves_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        const string text = "- [ ] Pick the colours";
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync(tab: ProjectDetailViewModel.PlansTab);
        using var _ = byHand;
        using var __ = byAgent;

        byHand.Press("Projects_Plans_New");
        byHand.Settle();
        byHand.TypeInto("Projects_Plans_Title", "The legend");
        Model(byHand).Plans.Selected!.TextDocument.Load(text);   // the text surface carries no id of its own
        byHand.Settle();
        byHand.Press("Projects_Plans_Save");
        await byAgent.AskedFirstAsync("write_plan", new JsonObject { ["title"] = "The legend", ["text"] = text }, () => Plans(agentConfig).Length == 0);
        Assert.AreEqual(1, Plans(handConfig).Length);
        CollectionAssert.AreEqual(Plans(handConfig), Plans(agentConfig));
        StringAssert.Contains((await byAgent.CalledAsync("read_plan", new JsonObject { ["plan"] = "The legend" })).AnswerToStep(0), "Pick the colours");

        // Agreed by the person on both; then an item it became is shown by its row, and by the tool.
        foreach (var page in new[] { byHand, byAgent })
        {
            await Model(page).Plans.AgreePlanCommand.ExecuteAsync(null);
            page.Settle();
        }
        byHand.Press("Projects_Plans_OpenItem");
        await byAgent.CalledAsync("show_backlog_item", new JsonObject { ["item"] = "Pick the colours" });
        Assert.AreEqual("Pick the colours", Model(byHand).SelectedItem?.Title);
        Assert.AreEqual("Pick the colours", Model(byAgent).SelectedItem?.Title);

        static string[] Plans(ProjectsConfig config) =>
            [.. new ProjectPlans(new ProjectOperations(config), ProjectFixture.Folder).Read().Plans.Select(plan => $"{plan.Title}|{plan.Text}|{plan.Agreed is null}")];
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/read_tasks")]
    [AgentCovers("tool:ProjectDetail/write_task")]
    [AgentCovers("action:Projects/Projects_Detail_MakeTask")]
    [AgentCovers("action:Projects/Projects_Tasks_New")]
    [AgentCovers("action:Projects/Projects_Tasks_Title")]
    [AgentCovers("action:Projects/Projects_Tasks_MayBacklog")]
    [AgentCovers("action:Projects/Projects_Tasks_MayPlans")]
    [AgentCovers("action:Projects/Projects_Tasks_MayFiles")]
    [AgentCovers("action:Projects/Projects_Tasks_Minutes")]
    [AgentCovers("action:Projects/Projects_Tasks_Steps")]
    [AgentCovers("action:Projects/Projects_Tasks_Save")]
    [CoversNode("projects-ai-act-read-tasks")]
    [CoversNode("projects-ai-act-write-task")]
    public void ATaskWritten_IsTheOneTheTasksTabSaves_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        const string item = "Draw the legend";
        var (byHand, byAgent, handConfig, agentConfig) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;

        byHand.Pick("Projects_Detail_Backlog", Item(byHand, item));
        byHand.Press("Projects_Detail_MakeTask");
        byHand.Settle();
        byHand.TypeInto("Projects_Tasks_Title", "Legend");
        byHand.Toggle("Projects_Tasks_MayBacklog");
        byHand.Toggle("Projects_Tasks_MayPlans");
        byHand.Toggle("Projects_Tasks_MayFiles");
        byHand.Named<NumericUpDown>("Projects_Tasks_Minutes").Value = 10;
        byHand.Named<NumericUpDown>("Projects_Tasks_Steps").Value = 15;
        Model(byHand).Tasks.Selected!.TextDocument.Load("Draw it.");   // the text surface carries no id of its own
        byHand.Settle();
        byHand.Press("Projects_Tasks_Save");
        await byAgent.AskedFirstAsync("write_task", new JsonObject
        {
            ["title"] = "Legend", ["text"] = "Draw it.", ["item"] = item, ["may"] = "backlog, plans, files", ["minutes"] = "10", ["steps"] = "15",
        }, () => Tasks(agentConfig).Length == 0);

        Assert.AreEqual(1, Tasks(handConfig).Length);
        CollectionAssert.AreEqual(Tasks(handConfig), Tasks(agentConfig));
        StringAssert.Contains((await byAgent.CalledAsync("read_tasks")).AnswerToStep(0), "never run");

        byHand.Press("Projects_Tasks_New");
        Assert.AreEqual(1, Tasks(handConfig).Length, "one begun is not kept until it is saved");

        static string[] Tasks(ProjectsConfig config)
        {
            var ops = new ProjectOperations(config);
            var backlog = ops.GetProjectInfo(ProjectFixture.Folder).Backlog;
            return [.. new AgentTasks(ops, ProjectFixture.Folder).Read().Tasks.Select(task =>
                $"{task.Title}|{task.Text}|{string.Join(",", task.May.Order())}|{task.Minutes}|{task.Steps}|{backlog.FirstOrDefault(one => one.Id == task.Item)?.Title}")];
        }
    });
}
