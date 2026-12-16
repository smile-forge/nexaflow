using System.Threading.Tasks;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Common;
using Nexaflow.Shell.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit.Elevation;

/// <summary>A session's elevation, as a feature asks for it (<see cref="IShellServices.RunElevatedAsync"/>), where the system offers none.</summary>
[TestClass]
[CoversNode("sysinfo-elevation")]
public class SessionElevationTests
{
    [TestMethod]
    public async Task OnASystemWithNoWayToElevate_TheSessionSaysSo_AndRunsNothing()
    {
        IShellServices shell = TestRuntimes.FactoryWith(tasks: null, notify: _ => { }, canElevate: false)
                                           .CreateUnstarted(TestRuntimes.Saved(new Workspace())).ShellServices;

        var result = await shell.RunElevatedAsync(ElevatedRequest.Single(ElevatedOps.ServiceStart, (ElevatedArgs.ServiceName, "Spooler")));

        Assert.IsFalse(result.Success);
        Assert.AreEqual(ElevatedErrorKind.Unavailable, result.ErrorKind);
        Assert.IsFalse(result.WasDeclined, "nobody was asked");
    }
}
