using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Projects;

/// <summary>What a project opens on: the assistant's changes since the last visit, what is under way and waiting, and the
/// conversations started from it. Each test works in its own temp folder.</summary>
[TestClass]
public class ProjectOverviewTests
{
    private sealed class SetClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 21, 9, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly SetClock _clock = new();
    private ProjectsConfig _config = null!;
    private ProjectOperations _ops = null!;
    private IWorkspaceLocalData _local = null!;

    [TestInitialize]
    public void Setup()
    {
        var root = TestTemp.CreateSubdirectory("proj-overview-").FullName;
        _config  = new ProjectsConfig { EnableProjects = true, ProjectDirectory = Directory.CreateDirectory(Path.Combine(root, "projects")).FullName };
        _ops     = new ProjectOperations(_config, clock: _clock);
        _local   = Substitute.For<IWorkspaceLocalData>();
        _local.FolderFor(Arg.Any<string>()).Returns(call => Path.Combine(root, "local", call.Arg<string>()));
        Directory.CreateDirectory(Path.Combine(_config.ProjectDirectory, "alpha"));
    }

    /// <summary>The project's page, in front of the person.</summary>
    private ProjectDetailViewModel Open(ProjectVisits? visits = null, IShellServices? shell = null, IAIService? ai = null)
    {
        var page = new ProjectDetailViewModel(_ops, _config, "alpha", shell, ai, visits);
        page.Arrive();
        return page;
    }

    private void AsAgent(Action act) => _ops.ActingAs(ProjectActor.Agent, () => { act(); return 0; });

    [TestMethod]
    [CoversNode("projects-detail-tabs")]
    public void AProjectWithNothingInIt_OpensWhereItIsDescribed_AndAnyOtherOnItsOverview()
    {
        Assert.AreEqual(ProjectDetailViewModel.DetailsTab, Open().SelectedTabIndex);

        _ops.AddToDo("alpha", "One");
        Assert.AreEqual(ProjectDetailViewModel.OverviewTab, Open().SelectedTabIndex);
    }

    [TestMethod]
    [CoversNode("projects-overview-changes")]
    public async Task TheAssistantsChangesSinceTheLastVisit_AreMarked_AndOnlyThose()
    {
        var one    = _ops.AddToDo("alpha", "One");
        var visits = new ProjectVisits(_local);
        var first  = Open(visits);
        AsAgent(() => _ops.ProgressToDo("alpha", one));
        _clock.Now += TimeSpan.FromMinutes(5);
        first.Release();
        await visits.WhenWrittenAsync();

        _clock.Now += TimeSpan.FromHours(1);
        AsAgent(() => _ops.AddToDo("alpha", "Two"));
        _ops.AddToDo("alpha", "Three");

        // As the app started again finds it: the visit is read from the file.
        visits = new ProjectVisits(_local);
        var second = Open(visits);
        CollectionAssert.AreEqual(new[] { false, true, false, false }, second.Overview.Changes.Select(change => change.IsNew).ToArray(),
                                  "newest first: mine, the assistant's while I was away, what it did while I was here, mine");
        StringAssert.Contains(second.Overview.SinceText, ProjectTimes.Shown(new DateTime(2026, 12, 21, 9, 5, 0, DateTimeKind.Utc)));

        _clock.Now += TimeSpan.FromMinutes(1);
        second.Release();
        Assert.IsFalse(Open(visits).Overview.Changes.Any(change => change.IsNew), "seen on the visit before");
    }

    [TestMethod]
    [CoversNode("projects-overview-changes")]
    public void AProjectOnlyPinnedToAConversation_IsNotVisited()
    {
        _ops.AddToDo("alpha", "One");
        var visits = new ProjectVisits(_local);
        Open(visits).Release();
        var project = _ops.GetProjectId("alpha");
        var seen    = visits.LastVisit(project);

        _clock.Now += TimeSpan.FromHours(1);
        new ProjectDetailViewModel(_ops, _config, "alpha", visits: visits).Release();

        Assert.AreEqual(seen, visits.LastVisit(project));
    }

    [TestMethod]
    [CoversNode("projects-overview-items")]
    public void WhatIsUnderWayAndWhatWaits_AreTheOpenItemsOnly()
    {
        var ids = new[] { "Not started", "Started", "Finished", "Cancelled" }.Select(title => _ops.AddToDo("alpha", title)).ToArray();
        _ops.ProgressToDo("alpha", ids[1]);
        _ops.SetToDoStatus("alpha", ids[2], "AwaitingFinalisation");
        _ops.CancelToDo("alpha", ids[3]);
        _ops.ModifyToDo("alpha", ids[0], waitingOn: "Sam");
        _ops.ModifyToDo("alpha", ids[3], waitingOn: "nobody now");

        var page     = Open();
        var overview = page.Overview;
        var (underWay, waiting, changes) = (overview.UnderWay, overview.Waiting, overview.Changes);
        page.ReadAgain();
        Assert.AreSame(underWay, overview.UnderWay, "nothing changed, so nothing is drawn again");
        Assert.AreSame(waiting, overview.Waiting);
        Assert.AreSame(changes, overview.Changes);

        CollectionAssert.AreEqual(new[] { ids[1] }, overview.UnderWay.Select(item => item.Id).ToArray());
        CollectionAssert.AreEqual(new[] { ids[0] }, overview.Waiting.Select(item => item.Id).ToArray());
        StringAssert.Contains(overview.Waiting.Single().Note, "Sam");
    }

    [TestMethod]
    [CoversNode("projects-backlog-ai")]
    [CoversNode("projects-overview-conversations")]
    public async Task AConversationStartedFromAnItem_IsListedWithWhatItCameTo_AndNoOtherIs()
    {
        var item = _ops.AddToDo("alpha", "One");
        var kept = new List<ConversationRecord> { new() { Title = "Something else" }, new() { Title = "Another project's", Origin = ProjectConversations.OriginOf(Guid.NewGuid(), item) } };
        var ai   = Substitute.For<IAIService>();
        ai.SaveConversationAsync(Arg.Do<ConversationRecord>(kept.Add)).Returns(Task.CompletedTask);
        ai.LoadConversationsAsync().Returns(_ => Task.FromResult<IEnumerable<ConversationRecord>>(kept));
        ai.LoadConversationArtifactAsync(Arg.Any<string>(), "analysis")
          .Returns("""{ "summary": "Do the small one first.", "keyDecisionPoints": [ "Start with the reader" ], "tone": "calm" }""");
        var shell = Substitute.For<IShellServices>();
        var page  = Open(shell: shell, ai: ai);

        await page.PlanWithAiCommand.ExecuteAsync(page.Backlog.Single());
        await page.Overview.ShowConversationsAsync();

        var listed = page.Overview.Conversations.Single();
        Assert.AreEqual(item, listed.Conversation.Item);
        Assert.AreEqual("Do the small one first.", listed.Summary);
        CollectionAssert.AreEqual(new[] { "Start with the reader" }, listed.Decisions.ToArray());

        var started = kept[^1].Id;
        shell.ClearReceivedCalls();
        page.Overview.OpenConversationCommand.Execute(listed);
        shell.Received(1).OpenTab("Conversation", Arg.Is<Dictionary<string, string>>(with => with["conversationId"] == started));
    }
}
