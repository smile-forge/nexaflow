using System.IO;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Projects;

/// <summary>A project's plans: the steps in one, what agreeing it does, where it stands, and the assistant's part. Each test works in
/// its own temp projects folder.</summary>
[TestClass]
public class ProjectPlanTests
{
    private ProjectsConfig _config = null!;
    private ProjectOperations _ops = null!;
    private ProjectPlans _plans = null!;
    private string _project = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        var root = TestTemp.CreateSubdirectory("proj-plans-").FullName;
        _config  = new ProjectsConfig { EnableProjects = true, ProjectDirectory = root };
        _ops     = new ProjectOperations(_config);
        _plans   = new ProjectPlans(_ops, "alpha");
        _project = Directory.CreateDirectory(Path.Combine(root, "alpha")).FullName;
    }

    private IReadOnlyList<BacklogItem> Backlog => _ops.GetProjectInfo("alpha").Backlog;

    private static Task<ToolResult> Call(ProjectDetailViewModel page, string tool, JsonObject args) =>
        page.GetClientTools().Single(one => one.Name == tool).InvokeAsync(args, CancellationToken.None);

    [TestMethod]
    [CoversNode("projects-plan-store")]
    public void Steps_AreTheTaskLinesNotIndentedTickedOrFenced_WithWhatIsBeneathThem()
    {
        var steps = ProjectPlan.StepsIn("# Aim\n- a bullet\n- [ ] Read it\n  From the top.\n\n  - [ ] a part of it\n- [x] Already done\n  its detail\n* [ ] Write it\r\nNot detail.\n```\n- [ ] an example\n```\n- [ ] \n");

        CollectionAssert.AreEqual(new PlanStep[] { new("Read it", "From the top.\n\n- [ ] a part of it"), new("Write it", "") }, steps.ToArray());
    }

    [TestMethod]
    [CoversNode("projects-plan-store")]
    public void AgreeingAPlan_PutsItsStepsInTheBacklogOnce_AndThePlanStandsWhereTheyDo()
    {
        _ops.AddToDo("alpha", "Already here");
        var plan = _plans.Save(new ProjectPlan { Title = "Reader", Text = "- [ ] One\n  how\n- [ ] Two" });
        Assert.AreEqual(PlanState.Draft, _plans.StateOf(plan, Backlog));

        Assert.IsNull(_plans.Agree(plan.Id, "- [ ] What it said before").Agreed, "nobody agreed to what it says now");
        Assert.AreEqual(1, Backlog.Count);
        plan = _plans.Agree(plan.Id, plan.Text);
        _plans.Agree(plan.Id, plan.Text);

        CollectionAssert.AreEqual(new[] { "Already here", "One", "Two" }, Backlog.Select(item => item.Title).ToArray());
        Assert.AreEqual(("how", plan.Id), (Backlog[1].Description, Backlog[1].Plan));
        Assert.AreEqual(PlanState.Agreed, _plans.StateOf(plan, Backlog));

        _ops.ProgressToDo("alpha", Backlog[1].Id);
        Assert.AreEqual(PlanState.UnderWay, _plans.StateOf(plan, Backlog));
        foreach (var item in Backlog.Skip(1)) _ops.CancelToDo("alpha", item.Id);
        Assert.AreEqual(PlanState.Done, _plans.StateOf(plan, Backlog));

        _plans.Delete(plan.Id);
        Assert.AreEqual(3, Backlog.Count, "the items stay");
    }

    [TestMethod]
    [CoversNode("projects-plan-store")]
    public void AnAgreementCutShort_IsFinishedByAgreeingAgain()
    {
        var plan = _plans.Save(new ProjectPlan { Title = "Reader", Text = "- [ ] One\n- [ ] Two" });
        _ops.AddToDo("alpha", "One", plan: plan.Id);

        _plans.Agree(plan.Id, plan.Text);

        CollectionAssert.AreEqual(new[] { "One", "Two" }, Backlog.Select(item => item.Title).ToArray());
    }

    [TestMethod]
    [CoversNode("projects-plans-editor")]
    public async Task ThePlansTab_AgreesWhatIsSaved_OnceThePersonConfirms()
    {
        var shell = Substitute.For<IShellServices>();
        var page  = new ProjectDetailViewModel(_ops, _config, "alpha", shell);
        page.Plans.NewPlanCommand.Execute(null);
        var row = page.Plans.Selected!;
        row.Title = "Reader";
        row.TextDocument.Load("- [ ] One");
        Assert.IsFalse(page.Plans.AgreePlanCommand.CanExecute(null), "not while it is unsaved");
        page.Plans.SavePlanCommand.Execute(null);
        Assert.AreSame(row, page.Plans.Selected);

        shell.ConfirmAsync("", "", null, null).ReturnsForAnyArgs(false);
        await page.Plans.AgreePlanCommand.ExecuteAsync(null);
        Assert.AreEqual(0, page.Backlog.Count);

        shell.ConfirmAsync("", "", null, null).ReturnsForAnyArgs(true);
        await page.Plans.AgreePlanCommand.ExecuteAsync(null);
        Assert.AreEqual("One", page.Backlog.Single().Title);
        Assert.AreEqual(PlanState.Agreed, row.State);
        Assert.IsFalse(page.Plans.AgreePlanCommand.CanExecute(null));

        page.Backlog.Single().ProgressCommand.Execute(null);
        Assert.AreEqual(PlanState.UnderWay, row.State);
        page.Plans.OpenItemCommand.Execute(page.Plans.Items.Single());
        Assert.AreEqual(ProjectDetailViewModel.BacklogTab, page.SelectedTabIndex);
    }

    [TestMethod]
    [CoversNode("projects-plans-editor")]
    public async Task APlanChangedElsewhere_IsAgreedOnlyAsThePersonWasLastShownIt()
    {
        var plan  = _plans.Save(new ProjectPlan { Title = "Reader", Text = "- [ ] One" });
        var shell = Substitute.For<IShellServices>();
        var page  = new ProjectDetailViewModel(_ops, _config, "alpha", shell);
        page.Plans.Selected = page.Plans.Rows.Single();
        Rewrite("- [ ] One\n- [ ] Two");   // before the page has heard of it

        var asked = new List<string>();
        shell.ConfirmAsync("", "", null, null).ReturnsForAnyArgs(call =>
        {
            asked.Add(call.ArgAt<string>(1));
            if (asked.Count == 1) Rewrite("- [ ] One\n- [ ] Two\n- [ ] Three");   // while the question is up
            return true;
        });
        await page.Plans.AgreePlanCommand.ExecuteAsync(null);

        CollectionAssert.AreEqual(new[] { Str.Format("Projects.Plans.AgreeFormat", 2), Str.Format("Projects.Plans.AgreeFormat", 3) }, asked);
        CollectionAssert.AreEqual(new[] { "One", "Two", "Three" }, page.Backlog.Select(item => item.Title).ToArray());

        void Rewrite(string text) => _plans.Save(new ProjectPlan { Id = plan.Id, Title = plan.Title, Text = text });
    }

    [TestMethod]
    [CoversNode("projects-ai-act-write-plan")]
    public async Task TheAssistant_WritesADraftAndRewritesIt_ButNotOneAgreedOrBeingEdited()
    {
        var item = _ops.AddToDo("alpha", "Build a reader");
        var page = new ProjectDetailViewModel(_ops, _config, "alpha");

        Assert.IsFalse((await Call(page, "write_plan", new() { ["title"] = "Reader", ["text"] = "- [ ] One", ["item"] = "Build a reader" })).IsError);
        Assert.IsFalse((await Call(page, "write_plan", new() { ["title"] = "Reader", ["text"] = "- [ ] One\n- [ ] Two", ["plan"] = "Reader" })).IsError);
        var plan = _plans.Read().Plans.Single();
        Assert.AreEqual((item, ProjectActor.Agent, "- [ ] One\n- [ ] Two"), (plan.Item, plan.By, plan.Text));
        StringAssert.Contains(page.GetContext(), "'Reader' [draft, not agreed yet]");
        Assert.IsFalse(page.GetClientTools().Any(tool => tool.Name.Contains("agree")), "agreeing is the person's");

        page.Plans.Rows.Single().TextDocument.Load("typed");
        Assert.IsTrue((await Call(page, "write_plan", new() { ["title"] = "Reader", ["text"] = "x", ["plan"] = "Reader" })).IsError);

        _plans.Agree(plan.Id, plan.Text);
        page = new ProjectDetailViewModel(_ops, _config, "alpha");
        StringAssert.Contains((await Call(page, "write_plan", new() { ["title"] = "Reader", ["text"] = "x", ["plan"] = "Reader" })).ModelText, "has been agreed");
        StringAssert.Contains((await Call(page, "read_plan", new() { ["plan"] = "reader" })).ModelText, "[Not Started] Two");
        StringAssert.Contains((await Call(page, "recall", new() { ["about"] = "Build a reader" })).ModelText, "plan 'Reader'");
    }
}
