using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.SystemInfo.Models;
using Nexaflow.Features.SystemInfo.ViewModels;
using Nexaflow.Features.SystemInfo.Views;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;

using Nexaflow.Visuals.Avalonia.Common.Tables;
using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The System Info pages as the Avalonia shell draws them, on the shell's own application and themes: each view is made from
/// its model, a value's verdict paints in its theme colour, a "?" hit is washed in place, the Services grid and the variables
/// list fill from a real gather of this machine, and every control a journey names carries its AutomationId.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("sysinfoview")]
public class SystemInfoViewsTests
{
    /// <summary>A shell that hands back the gather a page queues, for the test to run off the UI thread and then complete.</summary>
    private sealed class GatheringShell
    {
        private IBackgroundTask? _task;
        private Action<bool>? _done;

        public IShellServices Shell { get; } = Substitute.For<IShellServices>();

        public GatheringShell() =>
            Shell.When(s => s.QueueBackgroundTask(Arg.Any<IBackgroundTask>(), Arg.Any<Action<bool>>(), Arg.Any<CancellationToken>()))
                 .Do(ci => (_task, _done) = (ci.Arg<IBackgroundTask>(), ci.Arg<Action<bool>>()));

        /// <summary>Runs the queued gather here, off the UI thread, then completes it on the UI thread as the shell does.</summary>
        public void Gather()
        {
            _task!.RunAsync(CancellationToken.None).GetAwaiter().GetResult();
            HeadlessShell.Run(() => _done!(true));
        }
    }

    /// <summary>Shows <paramref name="view"/> in a window under <paramref name="theme"/>, the app's theme as the shell applies one.</summary>
    private static Window Show(Control view, ThemeOption theme = ThemeOption.Dark)
    {
        new ThemeManager(Application.Current!).Apply(theme);
        var window = new Window { Width = 1400, Height = 900, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static Color Token(Window window, string key)
    {
        Assert.IsTrue(window.TryFindResource(key, window.ActualThemeVariant, out var found), $"the theme has no {key}");
        return ((ISolidColorBrush)found!).Color;
    }

    private static Color Ink(TextBlock text) => ((ISolidColorBrush)text.Foreground!).Color;

    private static TextBlock Text(Control root, string text) =>
        root.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == text);

    private static IReadOnlyList<string> Ids(Control root) =>
        [.. root.GetSelfAndVisualDescendants().OfType<Control>().Select(AutomationProperties.GetAutomationId).OfType<string>().Distinct()];

    // ── Dashboard ─────────────────────────────────────────────────────────────

    private static SystemInfoViewModel Dashboard()
    {
        var vm = new SystemInfoViewModel(new GatheringShell().Shell, Substitute.For<IAIService>());
        vm.Sections.Add(new SystemInfoSection("Windows Security", "🛡️")
            .Add("Firewall", "On", SystemInfoStatus.Good)
            .Add("Secure Boot", "Off", SystemInfoStatus.Warning)
            .Add("Antivirus", "None", SystemInfoStatus.Bad)
            .Add("Edition", "Pro"));
        vm.Sections.Add(new SystemInfoSection("Storage", "💾", wide: true).Add("Volume C:", "Fixed"));
        return vm;
    }

    [TestMethod]
    [CoversNode("sysinfo-statuscolour")]
    public void AFactsValue_PaintsInItsVerdictsThemeColour_AndAPlainFactInTheTextColour() => HeadlessShell.Run(() =>
    {
        // Under a dark and a light theme, so a verdict is the theme's token and not a colour fixed in the view.
        foreach (var theme in new[] { ThemeOption.Dark, ThemeOption.Light })
        {
            var window = Show(new SystemInfoView(Dashboard()), theme);
            var view = (Control)window.Content!;

            Assert.AreEqual(Token(window, "SuccessBrush"), Ink(Text(view, "On")), theme.ToString());
            Assert.AreEqual(Token(window, "WarningBrush"), Ink(Text(view, "Off")), theme.ToString());
            Assert.AreEqual(Token(window, "DangerBrush"),  Ink(Text(view, "None")), theme.ToString());
            Assert.AreEqual(Token(window, "TextBrush"),    Ink(Text(view, "Pro")), theme.ToString());
            window.Close();
        }
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
    });

    [TestMethod]
    public void AWideSection_HasTheWiderCard() => HeadlessShell.Run(() =>
    {
        var window = Show(new SystemInfoView(Dashboard()));
        var cards = ((Control)window.Content!).GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("card")).ToList();

        CollectionAssert.AreEqual(new[] { 380d, 580d }, cards.Select(c => c.Bounds.Width).ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("sysinfo-search")]
    public void ASearchHit_IsWashedInPlace() => HeadlessShell.Run(() =>
    {
        var vm = Dashboard();
        var window = Show(new SystemInfoView(vm));
        var row = Text((Control)window.Content!, "Firewall").GetVisualAncestors().OfType<Grid>().First(g => g.Classes.Contains("fact"));
        Assert.IsNull(row.Background, "a fact no search found has no wash");

        vm.Sections[0].Items[0].IsSearchHit = true;
        Settle(window);

        Assert.AreEqual(Token(window, "Search.RowWash"), ((ISolidColorBrush)row.Background!).Color);
        window.Close();
    });

    [TestMethod]
    public void TheDashboard_CarriesTheIdsItsJourneyNames() => HeadlessShell.Run(() =>
    {
        var window = Show(new SystemInfoView(Dashboard()));

        CollectionAssert.IsSubsetOf(new[] { "SystemInfoView", "SysInfo_Refresh" }, Ids(window).ToArray());
        window.Close();
    });

    // ── Services ──────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("sysinfo-services-grid")]
    public void TheServicesGrid_FillsFromAGather_WithEachRowsControlsAndItsStateInColour()
    {
        var shell = new GatheringShell();
        ServicesViewModel vm = null!;
        HeadlessShell.Run(() => vm = new ServicesViewModel(shell.Shell));
        shell.Gather();

        HeadlessShell.Run(() =>
        {
            var window = Show(new ServicesView(vm));
            var view = (Control)window.Content!;

            Assert.IsTrue(view.GetVisualDescendants().OfType<NexaGridRow>().Any(r => r.IsVisible), "every Windows machine has services");
            CollectionAssert.IsSubsetOf(
                new[] { "ServicesView", "Services_Refresh", "Services_Start", "Services_Stop", "Services_Restart", "Services_Pause", "Services_Resume" },
                Ids(view).ToArray());

            // The RPC service runs on every Windows machine; filtered to it, its row is the one on screen.
            vm.FilterText = "RpcSs";
            Settle(window);
            var running = vm.VisibleServices.Single(s => s.Name.Equals("RpcSs", StringComparison.OrdinalIgnoreCase));
            Assert.IsTrue(running.IsRunning);

            // The grid keeps the rows it recycled in its tree, hidden: the cells asked for are the ones drawing this service.
            var status = view.GetVisualDescendants().OfType<TextBlock>()
                .Single(t => t.IsEffectivelyVisible && t.DataContext == running && t.Text == running.StatusLabel);
            Assert.AreEqual(Token(window, "SuccessBrush"), Ink(status));

            var pick = view.GetVisualDescendants().OfType<ComboBox>().Single(c => c.IsEffectivelyVisible && c.DataContext == running);
            Assert.AreSame(running.StartMode, pick.SelectedItem, "a row's startup type shows as one of the offered types");
            window.Close();
        });
    }

    // ── Environment variables ─────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("sysinfo-envvars-pathlist")]
    public void TheEntryEditor_ShowsOnlyForAListValue()
    {
        var shell = new GatheringShell();
        EnvironmentVariablesViewModel vm = null!;
        HeadlessShell.Run(() => vm = new EnvironmentVariablesViewModel(shell.Shell));
        shell.Gather();

        HeadlessShell.Run(() =>
        {
            var window = Show(new EnvironmentVariablesView(vm));
            var view = (Control)window.Content!;
            var addEntry = view.GetVisualDescendants().OfType<Button>()
                .Single(b => AutomationProperties.GetAutomationId(b) == "EnvVars_AddEntry");

            vm.EditValue = @"C:\one";
            Settle(window);
            Assert.IsFalse(addEntry.IsEffectivelyVisible, "a single value edits as plain text");

            vm.EditValue = @"C:\one;C:\two";
            Settle(window);
            Assert.IsTrue(addEntry.IsEffectivelyVisible, "a ';' list edits entry by entry");
            Assert.AreEqual(2, view.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Classes.Contains("entry")));

            CollectionAssert.IsSubsetOf(
                new[] { "EnvVarsView", "EnvVars_Scope", "EnvVars_Filter", "EnvVars_Add", "EnvVars_Refresh", "EnvVars_List",
                        "EnvVars_Value", "EnvVars_NewEntry", "EnvVars_Save", "EnvVars_Delete",
                        "EnvVars_EntryUp", "EnvVars_EntryDown", "EnvVars_EntryRemove" },
                Ids(view).ToArray());
            window.Close();
        });
    }

    [TestMethod]
    [CoversNode("sysinfo-envvars-scope")]
    public void TheScopePicker_NamesEachScopeByItsWords() => HeadlessShell.Run(() =>
    {
        var vm = new EnvironmentVariablesViewModel(new GatheringShell().Shell);
        var window = Show(new EnvironmentVariablesView(vm));
        var scope = ((Control)window.Content!).GetVisualDescendants().OfType<ComboBox>()
            .Single(c => AutomationProperties.GetAutomationId(c) == "EnvVars_Scope");

        Assert.AreEqual("User", scope.SelectedItem?.ToString());

        // Picked as a journey or a screen reader picks it: through UI Automation, with the list open. The shell's combo box
        // closes on the pick, so the next click lands where it is aimed.
        scope.IsDropDownOpen = true;
        Settle(window);
        ControlAutomationPeer.CreatePeerForElement(scope.ContainerFromIndex(1)!).GetProvider<ISelectionItemProvider>()!.Select();
        Settle(window);

        Assert.AreEqual(EnvScope.Machine, vm.SelectedScope, "picking a scope shows that scope");
        Assert.IsFalse(scope.IsDropDownOpen, "the pick closed the list");
        window.Close();
    });

    [TestMethod]
    [CoversNode("sysinfo-envvars-scope")]
    public void FilteringAwayTheSelectedVariable_ThenPickingTheOneLeft_SelectsIt()
    {
        var shell = new GatheringShell();
        EnvironmentVariablesViewModel vm = null!;
        HeadlessShell.Run(() => vm = new EnvironmentVariablesViewModel(shell.Shell));
        shell.Gather();

        HeadlessShell.Run(() =>
        {
            var window = Show(new EnvironmentVariablesView(vm));
            var list = ((Control)window.Content!).GetVisualDescendants().OfType<ListBox>()
                .Single(l => AutomationProperties.GetAutomationId(l) == "EnvVars_List");

            // As a journey does it: the scope picked, then the whole filter set at once, so the selected variable goes in the
            // same change that brings PATHEXT — every Windows machine's — to the top.
            vm.SelectedScopeOption = vm.Scopes.Single(o => o.Scope == EnvScope.Machine);
            Settle(window);
            Assert.IsNotNull(vm.SelectedVariable);
            Assert.AreNotEqual("PATHEXT", vm.SelectedVariable!.Name, "the first machine variable, not the one about to be picked");

            vm.FilterText = "PATHEXT";
            Settle(window);
            Assert.AreSame(vm.SelectedVariable, list.SelectedItem, "the list and the page agree on what is selected");

            list.SelectedItem = vm.VisibleVariables.Single();
            Settle(window);
            Assert.AreEqual("PATHEXT", vm.SelectedVariable?.Name);
            window.Close();
        });
    }
}
