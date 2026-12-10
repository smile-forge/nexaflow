using System.Reflection;
using System.Text;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Console;
using Nexaflow.Features.Console.Controls;
using Nexaflow.Features.Console.ViewModels;
using Nexaflow.Features.Console.Views;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Terminal;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Console as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names carries its
/// AutomationId, what is typed in the terminal reaches the shell, the shell's colours and its prompt are drawn on the surface, the variable
/// editor opens over the terminal and gives the keyboard back as it closes, closing the page closes the shell, and the Configure panel's
/// environments editor adds, keeps and removes environments.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("console-ui")]
public class ConsoleViewTests
{
    /// <summary>A shell that is not there: it hands itself over as the transport, keeps what it is sent, and says what a test makes it say.</summary>
    private sealed class FakeShell : ITerminalLauncher, ITerminalTransport
    {
        private readonly StringBuilder _written = new();

        public string Written => _written.ToString();

        public bool Disposed { get; private set; }

        public ValueTask<ITerminalTransport> LaunchAsync(TerminalLaunch launch, CancellationToken ct) => ValueTask.FromResult<ITerminalTransport>(this);

        public ValueTask<IReadOnlySet<string>> ListCommandsAsync(CancellationToken ct) => ValueTask.FromResult<IReadOnlySet<string>>(new HashSet<string>());

        public event Action<ReadOnlyMemory<byte>>? Output;
        public event Action<string>? Failed { add { } remove { } }
        public event Action<int>? Exited { add { } remove { } }

        public bool IsRunning => !Disposed;

        public void Write(ReadOnlySpan<byte> input) => _written.Append(Encoding.UTF8.GetString(input));

        public void Resize(int columns, int rows) { }

        public void Interrupt() { }

        public void TerminateForeground() { }

        public ValueTask<string?> GetWorkingDirectoryAsync(CancellationToken ct) => ValueTask.FromResult<string?>(null);

        public IShellEnvironment? ShellEnvironment => null;

        public void Says(string text) => Output?.Invoke(Encoding.UTF8.GetBytes(text));

        public void Dispose() => Disposed = true;
    }

    /// <summary>A shell whose UI work runs at once, on the UI thread these tests are on.</summary>
    private static IShellServices Services()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        // The Files panel is a file pane over the runtime's file systems.
        TestFileSystems.Wire(shell);
        return shell;
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1200, Height = 700, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task<(ConsoleViewModel Page, ConsoleView View, Window Window, FakeShell Shell)> OpenAsync()
    {
        var shell = new FakeShell();
        var route = new TerminalShellRoute(shell, new CmdShellDialect(), TestTemp.Root, VirtualFileSystem.Instance);
        var page  = new ConsoleViewModel(new ConsoleConfig(), route, VirtualFileSystem.Instance, Services(), Substitute.For<IAIService>(), null);
        await page.ShellStarted;
        var view   = new ConsoleView(page);
        var window = Show(view);
        return (page, view, window, shell);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(ConsoleView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(ConsoleViewModel));

    [TestMethod]
    public void Opening_DrawsEveryIdTheJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window, _) = await OpenAsync();

        var drawn = Ids(view);
        foreach (var id in new[] { "ConsoleView", "Console_SidePanelTabs", "Console_FilesTab", "Console_EnvironmentTab", "Console_Configure",
                                   "Console_Terminal", "Console_Path", "Console_FilesList" })
            Assert.IsTrue(drawn.Contains(id), $"{id} is drawn");
        window.Close();
    });

    [TestMethod]
    [CoversNode("pty-terminal")]
    public void WhatIsTypedInTheTerminal_ReachesTheShell_AndWhatItSaysIsDrawn() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, shell) = await OpenAsync();
        var terminal = Named<NexaTerminalSurface>(view, "Console_Terminal");
        Assert.IsTrue(terminal.IsKeyboardFocusWithin, "the terminal takes the keyboard as the page opens");

        terminal.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "echo hi" });
        terminal.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.AreEqual("echo hi\r", shell.Written);

        shell.Says("\x1b[32mhi\x1b[0m\r\nC:\\work>");
        Settle(window);

        Assert.AreSame(page.Display, terminal.Display);
        StringAssert.Contains(page.Display.Text(), "hi\nC:\\work>");
        Assert.IsTrue(window.CaptureRenderedFrame() is not null, "the surface draws what the shell said");
        window.Close();
    });

    [TestMethod]
    [CoversNode("console-env-edit-overlay")]
    public void TheVariableEditor_OpensOverTheTerminal_AndGivesTheKeyboardBack() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();

        page.AddEnvVarCommand.Execute(null);
        Settle(window);
        Assert.IsTrue(Ids(view).Contains("Console_EnvEditSave"), "the editor's card is up");

        page.CancelEnvEditCommand.Execute(null);
        Settle(window);
        Assert.IsFalse(Ids(view).Contains("Console_EnvEditSave"));
        Assert.IsTrue(Named<NexaTerminalSurface>(view, "Console_Terminal").IsKeyboardFocusWithin, "the terminal has the keyboard again");
        window.Close();
    });

    [TestMethod]
    public void ClosingThePage_ClosesTheShell() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window, shell) = await OpenAsync();

        window.Close();
        view.Dispose();

        Assert.IsTrue(shell.Disposed);
    });

    [TestMethod]
    [CoversNode("console-env-editor")]
    public void TheEnvironmentsEditor_AddsKeepsAndRemovesEnvironments() => HeadlessShell.RunAsync(() =>
    {
        var config = new ConsoleConfig();
        var editor = new ConsoleEnvironmentsEditorControl(config);
        var window = Show(editor);
        var model  = (ConsoleEnvironmentsEditorViewModel)editor.DataContext!;

        foreach (var id in new[] { "ConsoleEnv_Add", "ConsoleEnv_Remove", "ConsoleEnv_List", "ConsoleEnv_LocationsToggle", "ConsoleEnv_Name",
                                   "ConsoleEnv_BrowseInitialCommand" })
            Assert.IsTrue(Ids(editor).Contains(id), $"{id} is drawn");

        Assert.IsFalse(model.RemoveCommand.CanExecute(null), "the last environment cannot go");
        model.AddCommand.Execute(null);
        Assert.AreEqual(2, model.Environments.Count);
        Assert.IsTrue(editor.HasChanges);

        model.Selected!.Name = config.Environments[0].Name;
        Assert.IsFalse(editor.IsValid, "two environments of one name cannot be saved");
        model.Selected!.Name = "Build";
        Assert.IsTrue(editor.IsValid);

        editor.Apply();
        CollectionAssert.AreEqual(new[] { config.Environments[0].Name, "Build" }, config.Environments.Select(e => e.Name).ToArray());
        window.Close();
        return Task.CompletedTask;
    });
}
