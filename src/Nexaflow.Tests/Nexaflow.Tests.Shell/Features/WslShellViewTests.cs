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
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.Features.Wsl.Views;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.IO.Terminal;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Terminal;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The WSL shell as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names carries its
/// AutomationId, the distro is named in the path bar, what is typed in the terminal reaches the distro's shell and what it says is drawn,
/// the Environment panel switches between what the shell holds now and what a new shell starts with, the variable editor offers only the
/// distro's own scopes and gives the keyboard back as it closes, and closing the page closes the shell.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("wslshell-ui")]
public class WslShellViewTests
{
    private const string Distro = "::wsl-probe";

    /// <summary>A distro's shell that is not there: it hands itself over as the transport, keeps what it is sent, says what a test makes
    /// it say, and reads its variables as a distro's host would.</summary>
    private sealed class FakeDistro : ITerminalLauncher, ITerminalTransport, IShellEnvironment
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

        public ValueTask<string?> GetWorkingDirectoryAsync(CancellationToken ct) => ValueTask.FromResult<string?>("/home/adam");

        public IShellEnvironment? ShellEnvironment => this;

        public IReadOnlyList<ShellEnvironmentView> Views { get; } = [ShellEnvironmentView.Live, ShellEnvironmentView.Startup];

        public ValueTask<IReadOnlyDictionary<string, string>?> ReadAsync(ShellEnvironmentView view, CancellationToken ct)
            => ValueTask.FromResult<IReadOnlyDictionary<string, string>?>(view == ShellEnvironmentView.Live
                ? new Dictionary<string, string> { ["EDITOR"] = "vim", ["LANG"] = "C.UTF-8" }
                : new Dictionary<string, string> { ["HOME"] = "/home/adam" });

        public ValueTask<string?> FindStartupFileAsync(CancellationToken ct) => ValueTask.FromResult<string?>("/home/adam/.profile");

        public void Says(string text) => Output?.Invoke(Encoding.UTF8.GetBytes(text));

        public void Dispose() => Disposed = true;
    }

    /// <summary>A shell whose UI work runs at once, on the UI thread these tests are on.</summary>
    private static IShellServices Services()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        return shell;
    }

    /// <summary>The distro's file system: it names the distro <c>Probe</c>; nothing is listed in it.</summary>
    private static IVirtualFileSystem DistroFiles()
    {
        var files = Substitute.For<IVirtualFileSystem>();
        files.GetBreadcrumbs(Arg.Any<string>()).Returns([("Probe", Distro)]);
        files.GetDisplayName(Distro).Returns("Probe");
        files.EnumerateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Nothing());
        return files;
    }

    private static async IAsyncEnumerable<Nexaflow.IO.Common.Locations.LocationEntry> Nothing()
    {
        await Task.CompletedTask;
        yield break;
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

    private static async Task<(WslShellViewModel Page, WslShellView View, Window Window, FakeDistro Shell)> OpenAsync()
    {
        var shell = new FakeDistro();
        var route = new TerminalShellRoute(shell, new PosixShellDialect(Distro, "Probe", StringComparison.Ordinal), $@"{Distro}\home\adam", DistroFiles());
        var services = Services();
        var config   = new Nexaflow.Features.Wsl.WslConfig();
        var page     = new WslShellViewModel(route, services, Substitute.For<IAIService>(), config,
                                             new Nexaflow.Features.Wsl.Services.FolderSyncs(config, services, route.Files));
        await page.ShellStarted;
        var view   = new WslShellView(page);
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
        CollectionAssert.Contains(typeof(WslShellView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(WslShellViewModel));

    [TestMethod]
    public void Opening_DrawsEveryIdTheJourneyNames_AndNamesTheDistro() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();

        var drawn = Ids(view);
        foreach (var id in new[] { "WslShellView", "Wsl_Distro", "Wsl_Path", "Wsl_SidePanelTabs", "Wsl_FilesTab", "Wsl_EnvironmentTab",
                                   "Wsl_FilesList", "Wsl_Terminal", "Wsl_History" })
            Assert.IsTrue(drawn.Contains(id), $"{id} is drawn");
        Assert.AreEqual("Probe", Named<TextBlock>(view, "Wsl_Distro").Text, "the distro is named ahead of its folder");
        Assert.AreEqual("/home/adam", Named<TextBlock>(view, "Wsl_Path").Text, "the folder, as Linux names it");
        window.Close();
    });

    [TestMethod]
    [CoversNode("wslshell-shell")]
    public void WhatIsTypedInTheTerminal_ReachesTheDistrosShell_AndWhatItSaysIsDrawn() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, shell) = await OpenAsync();
        var terminal = Named<NexaTerminalSurface>(view, "Wsl_Terminal");
        Assert.IsTrue(terminal.IsKeyboardFocusWithin, "the terminal takes the keyboard as the page opens");

        terminal.RaiseEvent(new TextInputEventArgs { RoutedEvent = InputElement.TextInputEvent, Text = "ls -la" });
        terminal.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        Assert.AreEqual("ls -la\r", shell.Written);

        shell.Says("\x1b[34mbin\x1b[0m  etc\r\nadam@probe:~$ ");
        Settle(window);

        Assert.AreSame(page.Display, terminal.Display);
        StringAssert.Contains(page.Display.Text(), "bin  etc\nadam@probe:~$");
        Assert.IsTrue(window.CaptureRenderedFrame() is not null, "the surface draws what the shell said");
        window.Close();
    });

    [TestMethod]
    [CoversNode("wslshell-env-panel")]
    public void TheEnvironmentPanel_SwitchesBetweenWhatTheShellHoldsAndWhatANewShellStartsWith() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();
        Named<TabItem>(view, "Wsl_EnvironmentTab").IsSelected = true;
        Settle(window);

        var drawn = Ids(view);
        foreach (var id in new[] { "Wsl_EnvLive", "Wsl_EnvStartup", "Wsl_EnvFilter", "Wsl_AddEnvVar", "Wsl_EnvList" })
            Assert.IsTrue(drawn.Contains(id), $"{id} is drawn");
        CollectionAssert.AreEqual(new[] { "EDITOR", "LANG" }, page.VisibleEnvVars.Select(v => v.Name).ToArray(), "the distro's, live");

        Named<RadioButton>(view, "Wsl_EnvStartup").IsChecked = true;
        Settle(window);
        CollectionAssert.AreEqual(new[] { "HOME" }, page.VisibleEnvVars.Select(v => v.Name).ToArray(), "a new shell's");
        window.Close();
    });

    [TestMethod]
    [CoversNode("wslshell-env-edit")]
    public void TheVariableEditor_OffersOnlyTheDistrosScopes_AndGivesTheKeyboardBack() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();

        page.AddEnvVarCommand.Execute(null);
        Settle(window);
        Assert.IsTrue(Ids(view).Contains("Wsl_EnvEditSave"), "the editor's card is up");
        CollectionAssert.AreEqual(new[] { EnvScope.Live, EnvScope.Startup }, page.EnvScopeChoices.Select(c => c.Scope).ToArray(),
                                  "this shell, or new ones — never Windows' user or machine");

        page.CancelEnvEditCommand.Execute(null);
        Settle(window);
        Assert.IsFalse(Ids(view).Contains("Wsl_EnvEditSave"));
        Assert.IsTrue(Named<NexaTerminalSurface>(view, "Wsl_Terminal").IsKeyboardFocusWithin, "the terminal has the keyboard again");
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
}
