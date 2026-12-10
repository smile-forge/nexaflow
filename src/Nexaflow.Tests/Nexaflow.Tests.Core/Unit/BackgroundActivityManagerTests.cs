using Nexaflow.Shell.Models;
using Nexaflow.Shell.Services;
using Nexaflow.Tests.Fixtures;
using TaskStatus = Nexaflow.Session.Models.TaskStatus;

namespace Nexaflow.Tests.Core.Unit;

[TestClass]
[CoversNode("chrome-activity-handle")]
public class BackgroundActivityManagerTests
{
    // The manager captures the constructing thread's dispatcher (the test thread here), so its
    // Dispatch sees CheckAccess == true and runs every action synchronously — all mutations inline.

    /// <summary>The idle line: completed, and blank — the ticker words it (ActivityTickerTests), so it carries no key.</summary>
    private static bool IsIdle(BackgroundTask task) => task.Status == TaskStatus.Completed && task.Description.Length == 0;

    [TestMethod]
    public void Constructor_InsertsIdlePlaceholder()
    {
        var mgr = new BackgroundActivityManager(TestRuntimes.CurrentUi());

        Assert.AreEqual(1, mgr.Tasks.Count);
        Assert.IsTrue(IsIdle(mgr.Tasks[0]), $"the first task reads '{mgr.Tasks[0].Description}', {mgr.Tasks[0].Status}");
        Assert.IsFalse(mgr.IsActive);
    }

    [TestMethod]
    public void StartActivity_RemovesIdleAndAddsTask()
    {
        var mgr = new BackgroundActivityManager(TestRuntimes.CurrentUi());

        mgr.StartActivity("Syncing");

        Assert.AreEqual(1, mgr.Tasks.Count);
        Assert.AreEqual("Syncing", mgr.Tasks[0].Description);
        Assert.IsTrue(mgr.IsActive);
    }

    [TestMethod]
    public void Complete_SetsStatusCompleted()
    {
        var mgr = new BackgroundActivityManager(TestRuntimes.CurrentUi());
        var handle = mgr.StartActivity("Work");
        var task = mgr.Tasks[0];

        handle.Complete();

        Assert.AreEqual(TaskStatus.Completed, task.Status);
    }

    [TestMethod]
    public void Fail_SetsStatusFailedAndAppendsReason()
    {
        var mgr = new BackgroundActivityManager(TestRuntimes.CurrentUi());
        var handle = mgr.StartActivity("Work");
        var task = mgr.Tasks[0];

        handle.Fail("disk full");

        Assert.AreEqual(TaskStatus.Failed, task.Status);
        StringAssert.Contains(task.Description, "disk full");
    }

    [TestMethod]
    public void Fail_NullReason_DoesNotAppendSeparator()
    {
        var mgr = new BackgroundActivityManager(TestRuntimes.CurrentUi());
        var handle = mgr.StartActivity("Work");
        var task = mgr.Tasks[0];

        handle.Fail(null);

        Assert.AreEqual(TaskStatus.Failed, task.Status);
        Assert.AreEqual("Work", task.Description);
    }

    [TestMethod]
    public void LastComplete_RestoresIdlePlaceholderAndClearsIsActive()
    {
        var mgr = new BackgroundActivityManager(TestRuntimes.CurrentUi());
        var handle = mgr.StartActivity("Work");

        handle.Complete();

        Assert.IsFalse(mgr.IsActive);
        // Idle is re-inserted; the completed task stays, idle is prepended
        Assert.IsTrue(IsIdle(mgr.Tasks[0]));
        Assert.AreEqual("Work", mgr.Tasks[1].Description);
    }

    [TestMethod]
    public void IsActiveChanged_FiresOnStartAndOnLastComplete()
    {
        var mgr = new BackgroundActivityManager(TestRuntimes.CurrentUi());
        var events = new List<bool>();
        mgr.IsActiveChanged += (_, v) => events.Add(v);

        var handle = mgr.StartActivity("Work");
        handle.Complete();

        CollectionAssert.AreEqual(new[] { true, false }, events);
    }

    [TestMethod]
    public void MultipleActivities_IdleAbsentUntilBothComplete()
    {
        var mgr = new BackgroundActivityManager(TestRuntimes.CurrentUi());
        var h1 = mgr.StartActivity("A");
        var h2 = mgr.StartActivity("B");

        h1.Complete();
        Assert.IsTrue(mgr.IsActive);
        Assert.IsFalse(mgr.Tasks.Any(IsIdle));

        h2.Complete();
        Assert.IsFalse(mgr.IsActive);
        Assert.IsTrue(IsIdle(mgr.Tasks[0]));
    }
}
