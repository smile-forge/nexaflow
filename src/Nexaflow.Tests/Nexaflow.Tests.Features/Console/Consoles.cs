using Nexaflow.Features.Common;
using Nexaflow.Features.Console;
using Nexaflow.Features.Console.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.IO.Terminal;
using NSubstitute;

namespace Nexaflow.Tests.Features.Console;

/// <summary>The Console page over a shell that is not there (<see cref="FakeTerminal"/>), for a test to drive its view-model.</summary>
internal static class Consoles
{
    /// <summary>A Console on <paramref name="terminal"/>, opened in <paramref name="folder"/>, with <paramref name="config"/>'s environments.</summary>
    public static ConsoleViewModel Cmd(IShellServices? shell = null, FakeTerminal? terminal = null, ConsoleConfig? config = null,
                                       string? folder = null, TerminalEnvironment? environment = null, bool pickerPending = false)
        => new(config ?? new ConsoleConfig(), (terminal ?? new FakeTerminal()).AsCmd(folder), VirtualFileSystem.Instance,
               shell ?? Substitute.For<IShellServices>(), Substitute.For<IAIService>(), environment, pickerPending);

    /// <summary>A shell whose UI work runs at once, so what the console shows can be read straight after.</summary>
    public static IShellServices RunningShell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<System.Action>()).Returns(call => { call.Arg<System.Action>()(); return System.Threading.Tasks.Task.CompletedTask; });
        return shell;
    }
}
