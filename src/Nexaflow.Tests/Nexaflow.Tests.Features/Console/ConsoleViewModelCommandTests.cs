using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Console;
using Nexaflow.IO.Terminal;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Console;

/// <summary>
/// The Console page's chrome, headless, over a shell that is not there: the variable editor, the launch-time environment picker, the
/// Configure link, the variables' filter, the AI-bar command gate, and the commands a page sends — its environment's start-up command at
/// the first prompt, a folder it is re-opened on.
/// </summary>
[TestClass]
[CoversNode("console-env-edit-overlay")]
[CoversNode("console-launch-picker")]
public class ConsoleViewModelCommandTests
{
    private static TerminalEnvironment Env(string name, string? initialCommand = null) => new() { Name = name, InitialCommand = initialCommand };

    private static ConsoleConfig With(params TerminalEnvironment[] environments) => new() { Environments = [.. environments] };

    // ── Configure link ───────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("console-configure-button")]
    public void TheConfigureLink_IsShown_ForTheConsolesEnvironments()
        => Assert.IsTrue(Consoles.Cmd().ShowConfigureButton, "the console's environments have a Configure section to open");

    // ── Variable editor ──────────────────────────────────────────────────────

    [TestMethod]
    public void AddEnvVar_OpensOverlay_AsNew_WithEditableName()
    {
        var vm = Consoles.Cmd();

        vm.AddEnvVarCommand.Execute(null);

        Assert.IsTrue(vm.EnvEditVisible, "Add opens the env-edit overlay");
        Assert.IsFalse(vm.EnvEditNameReadOnly, "a new variable can name itself");
        Assert.AreEqual(string.Empty, vm.EnvEditName);
        Assert.AreEqual(string.Empty, vm.EnvEditValue);
        Assert.AreEqual(EnvScope.Session, vm.EnvEditScope, "the overlay defaults to the Session scope");
        Assert.AreEqual(EnvScope.Session, vm.EnvEditScopeChoice!.Scope, "and the selector shows it");
    }

    [TestMethod]
    public void EditEnvVar_OpensOverlay_WithReadOnlyNameAndExistingValues()
    {
        var vm = Consoles.Cmd();

        vm.EditEnvVarCommand.Execute(new EnvVar { Name = "PATH", Value = "C:\\bin" });

        Assert.IsTrue(vm.EnvEditVisible);
        Assert.IsTrue(vm.EnvEditNameReadOnly, "the name is fixed when editing an existing variable");
        Assert.AreEqual("PATH", vm.EnvEditName);
        Assert.AreEqual("C:\\bin", vm.EnvEditValue);
    }

    [TestMethod]
    public void TheScopeSelector_SetsTheScopeTheEditWritesTo()
    {
        var vm = Consoles.Cmd();
        vm.AddEnvVarCommand.Execute(null);

        vm.EnvEditScopeChoice = vm.EnvScopeChoices.Single(choice => choice.Scope == EnvScope.User);

        Assert.AreEqual(EnvScope.User, vm.EnvEditScope);
        CollectionAssert.AreEqual(new[] { EnvScope.Session, EnvScope.User, EnvScope.Machine },
                                  vm.EnvScopeChoices.Select(choice => choice.Scope).ToArray(), "this computer's three, each with its words");
        Assert.IsTrue(vm.EnvScopeChoices.All(choice => choice.Label.Length > 0));
    }

    [TestMethod]
    public void ASessionVariable_IsSetInTheRunningShell()
    {
        var terminal = new FakeTerminal();
        var vm = Consoles.Cmd(terminal: terminal);
        vm.AddEnvVarCommand.Execute(null);
        vm.EnvEditName  = "NEXA_PROBE";
        vm.EnvEditValue = "on";

        vm.ConfirmEnvEditCommand.Execute(null);

        Assert.IsFalse(vm.EnvEditVisible);
        StringAssert.Contains(terminal.Written, "set \"NEXA_PROBE=on\"", "a set the shell itself runs, so it takes effect there");
        Assert.AreEqual("NEXA_PROBE", vm.EnvVars.Single(v => v.Name == "NEXA_PROBE").Name, "and the panel shows it at once");
    }

    [TestMethod]
    public void CancelEnvEdit_HidesOverlay()
    {
        var vm = Consoles.Cmd();
        vm.AddEnvVarCommand.Execute(null);

        vm.CancelEnvEditCommand.Execute(null);

        Assert.IsFalse(vm.EnvEditVisible, "Cancel dismisses the env-edit overlay");
    }

    // ── Launch-time environment picker ───────────────────────────────────────

    [TestMethod]
    public void ShowEnvironmentPicker_PopulatesOptions_AndShows()
    {
        var vm = Consoles.Cmd();

        vm.ShowEnvironmentPicker([Env("cmd"), Env("dev")], @"C:\proj");

        Assert.IsTrue(vm.EnvPickerVisible, "the picker becomes visible");
        Assert.IsFalse(vm.AlwaysUseHere, "the 'always use here' checkbox resets each time the picker opens");
        CollectionAssert.AreEqual(new[] { "cmd", "dev" }, vm.EnvPickerOptions.Select(e => e.Name).ToList(),
                                  "the picker lists exactly the offered environments, in order");
    }

    [TestMethod]
    public void CancelEnvPicker_HidesPicker_AndTheFirstEnvironmentRuns()
    {
        var terminal = new FakeTerminal();
        var vm = Consoles.Cmd(terminal: terminal, config: With(Env("cmd", "echo first"), Env("dev", "echo second")), pickerPending: true);
        vm.ShowEnvironmentPicker([Env("cmd", "echo first"), Env("dev", "echo second")], @"C:\proj");

        vm.CancelEnvPickerCommand.Execute(null);

        Assert.IsFalse(vm.EnvPickerVisible, "Cancel dismisses the launch picker");
        StringAssert.Contains(terminal.Written, "echo first", "with no choice made, the first environment it is");
    }

    [TestMethod]
    public void PickEnvironment_HidesPicker_RunsIt_AndRemembersItWhenAsked()
    {
        var shell  = Consoles.RunningShell();
        var config = With(Env("cmd"), Env("dev", "echo dev"));
        var terminal = new FakeTerminal();
        var vm  = Consoles.Cmd(shell, terminal, config, pickerPending: true);
        var dev = config.Environments[1];
        vm.ShowEnvironmentPicker(config.Environments, @"C:\proj");
        vm.AlwaysUseHere = true;

        vm.PickEnvironmentCommand.Execute(dev);

        Assert.IsFalse(vm.EnvPickerVisible, "picking an environment dismisses the picker");
        StringAssert.Contains(terminal.Written, "echo dev");
        Assert.AreEqual("dev", config.FindBoundEnvName(@"C:\proj", System.StringComparison.OrdinalIgnoreCase), "always use it here");
    }

    // ── Environment-variable filter ──────────────────────────────────────────

    [TestMethod]
    [CoversNode("console-env-panel")]
    public void EnvFilter_NarrowsTheListedVariables_ByNameOrValue_CaseInsensitive()
    {
        var vm = Consoles.Cmd();
        vm.EnvVars.Clear();
        vm.EnvVars.Add(new EnvVar { Name = "PATH",   Value = "C:\\bin" });
        vm.EnvVars.Add(new EnvVar { Name = "TEMP",   Value = "C:\\tmp" });
        vm.EnvVars.Add(new EnvVar { Name = "EDITOR", Value = "notepad" });

        vm.EnvFilter = "path";   // matches the PATH name, case-insensitively
        Assert.AreEqual("PATH", vm.VisibleEnvVars.Single().Name, "the filter narrows to the matching name");

        vm.EnvFilter = "notepad";   // matches only by value
        Assert.AreEqual("EDITOR", vm.VisibleEnvVars.Single().Name, "the filter also matches on the variable value");

        vm.EnvFilter = string.Empty;
        Assert.AreEqual(3, vm.VisibleEnvVars.Count, "clearing the filter restores the full list");
    }

    // ── AI-bar command gate ──────────────────────────────────────────────────

    [TestMethod]
    public void ABlankBar_IsNoCommand()
        => Assert.AreEqual(ConsoleLineVerdict.Request, Consoles.Cmd().JudgeConsoleLine("   "),
            "nothing typed in the bar is never an Enter in the shell");

    // ── Start-up command and re-opening ──────────────────────────────────────

    [TestMethod]
    [CoversNode("console-environments-group")]
    public async Task TheEnvironmentsStartupCommand_WaitsForTheFirstPrompt()
    {
        var terminal = new FakeTerminal();
        var config = With(Env("Build", "echo ready"));
        var vm = Consoles.Cmd(Consoles.RunningShell(), terminal, config, folder: @"C:\work", environment: config.Environments[0]);
        await vm.ShellStarted;
        Assert.AreEqual(string.Empty, terminal.Written, "nothing is sent before the shell shows its prompt");

        terminal.Emit(System.Text.Encoding.UTF8.GetBytes("Microsoft Windows\r\n\r\nC:\\work>"));

        StringAssert.Contains(terminal.Written, "echo ready\r");
        Assert.AreEqual("echo ready", vm.CommandHistory[0]);
    }

    [TestMethod]
    public async Task ReopenedOnAnotherFolder_TheConsoleChangesToIt_AndOnOneItCannotReach_SaysSo()
    {
        var terminal = new FakeTerminal();
        var vm = Consoles.Cmd(Consoles.RunningShell(), terminal, folder: @"C:\work");
        await vm.ShellStarted;

        vm.Reinitialize(new Dictionary<string, string> { ["path"] = @"D:\elsewhere" });
        StringAssert.Contains(terminal.Written, @"cd /d ""D:\elsewhere""");

        vm.Reinitialize(new Dictionary<string, string> { ["path"] = @"::wsl-probe\home" });
        StringAssert.Contains(vm.Display.Text(), "cannot reach", "a folder cmd cannot stand in is said, not sent");
    }
}
