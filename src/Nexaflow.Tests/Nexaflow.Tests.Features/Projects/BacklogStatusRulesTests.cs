using Nexaflow.Features.Projects.Model;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Projects;

/// <summary>The rules a workspace's backlog statuses keep before they can be saved, and the names a new status is given.</summary>
[TestClass]
[CoversNode("projects-backlog-states")]
public class BacklogStatusRulesTests
{
    [TestMethod]
    public void ALabel_IsAtFault_WhenBlank_OrTheSameAsAnother_IgnoringCaseAndSpace()
    {
        var faults = BacklogStatusRules.LabelFaults(["Doing", " doing ", "Done", "", null]);
        CollectionAssert.AreEqual(new[] { true, true, false, true, true }, faults);
    }

    [TestMethod]
    public void AListCanBeSaved_WithEveryLabelGood_AndExactlyOneCancelledState()
    {
        Assert.IsTrue(BacklogStatusRules.CanSave(["To do", "Done"], terminalCount: 1));
        Assert.IsFalse(BacklogStatusRules.CanSave(["To do", "Done"], terminalCount: 0), "no state to cancel into");
        Assert.IsFalse(BacklogStatusRules.CanSave(["To do", "Done"], terminalCount: 2));
        Assert.IsFalse(BacklogStatusRules.CanSave([], terminalCount: 1), "a backlog needs a status to stand in");
        Assert.IsFalse(BacklogStatusRules.CanSave(["To do", "to do"], terminalCount: 1));
    }

    [TestMethod]
    public void ANewKey_IsTheSlug_NumberedPastWhatIsTaken()
    {
        Assert.AreEqual("in-review", BacklogStatusRules.UniqueKey("  In  Review! ", ["status"]));
        Assert.AreEqual("status-3", BacklogStatusRules.UniqueKey("status", ["status", "status-2"]));
        Assert.AreEqual("status", BacklogStatusRules.Slug("!!!"), "nothing left of the text still makes a key");
    }

    [TestMethod]
    public void ANewLabel_IsNumberedPastTheOnesTaken_IgnoringCase()
    {
        Assert.AreEqual("New Status", BacklogStatusRules.UniqueLabel("New Status", ["Done"]));
        Assert.AreEqual("New Status 2", BacklogStatusRules.UniqueLabel("New Status", ["new status"]));
    }
}
