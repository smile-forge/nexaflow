using System.Linq;
using System.Threading.Tasks;
using Nexaflow.IO.Terminal;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Console;

/// <summary>The Console's cmd prompt lists this computer's variables, and keeps a change for the session, the Windows user
/// or the machine.</summary>
[TestClass]
[CoversNode("console-env-panel")]
public sealed class ConsoleEnvironmentTests
{
    [TestMethod]
    public async Task ThisComputersShell_ListsThisComputersVariables_AndItsScopes()
    {
        var terminal = Consoles.Cmd(Consoles.RunningShell(), folder: @"C:\work");
        await terminal.ShellStarted;

        Assert.IsTrue(terminal.EnvVars.Any(v => string.Equals(v.Name, "PATH", System.StringComparison.OrdinalIgnoreCase)));
        Assert.AreEqual(terminal.EnvVars.Count, terminal.VisibleEnvVars.Count, "with no filter, every one is listed");
        Assert.IsFalse(terminal.SwitchesEnvironment);
        CollectionAssert.AreEqual(new[] { EnvScope.Session, EnvScope.User, EnvScope.Machine }, terminal.EnvScopes.ToArray());
        Assert.AreEqual(@"C:\work", terminal.ShownPath);
    }
}
