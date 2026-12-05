using Nexaflow.Shell.Lifetime;
using Nexaflow.Shell.Platform;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Lifetime;

/// <summary>
/// How long the process runs: as long as its session, not its window count. The last window closing ends an ordinary run; a
/// resident one (<c>--prestart</c>) stays for the next launch, and an updating one is ended by its updater once the installer runs.
/// </summary>
[TestClass]
[CoversNode("ws-prestart-daemon")]
public class ShellLifetimeTests
{
    private static ShellLifetime Lifetime() => new([], PlatformServices.ForThisMachine());

    [TestMethod]
    public void TheLastWindowClosing_EndsAnOrdinaryRun()
    {
        var lifetime = Lifetime();
        lifetime.OnSessionIdle();
        Assert.IsTrue(lifetime.IsEnding);
    }

    [TestMethod]
    public void AResidentRun_OutlivesItsLastWindow()
    {
        var lifetime = Lifetime();
        lifetime.IsResident = true;
        lifetime.OnSessionIdle();
        Assert.IsFalse(lifetime.IsEnding);
    }

    [TestMethod]
    public void AnUpdatingRun_IsLeftToItsUpdater()
    {
        var lifetime = Lifetime();
        lifetime.IsUpdating = true;
        lifetime.OnSessionIdle();
        Assert.IsFalse(lifetime.IsEnding);
    }

    [TestMethod]
    public void Shutdown_EndsAnyRun()
    {
        var lifetime = Lifetime();
        lifetime.IsResident = true;
        lifetime.Shutdown(3);
        Assert.IsTrue(lifetime.IsEnding);
    }
}
