using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsApps.Models;
using Nexaflow.Features.WindowsApps.Services;
using Nexaflow.Features.WindowsApps.ViewModels;
using Nexaflow.Features.WindowsApps.Views;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Installed Apps page as the Avalonia shell draws it, on the shell's own application and themes: the grid shows the
/// page's rows and hands a header click to them, the filter box narrows them, a row's ⋯ and a right-click open the one
/// menu on that row with only the entries that apply, the Advanced options pane's column opens and closes with it, and
/// every control a journey names carries its AutomationId. Nothing is scanned or uninstalled: the apps come from an
/// in-memory source, and the shell's background queue runs inline.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("windowsapps-ui")]
public class WindowsAppsViewTests
{
    private sealed class AppsInMemory(params InstalledApp[] apps) : IInstalledAppSource
    {
        public AppSource Source => AppSource.Win32;
        public Task<IReadOnlyList<InstalledApp>> EnumerateAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<InstalledApp>>(apps);
        public Task<AppOperationResult> UninstallAsync(InstalledApp app, CancellationToken ct) => Task.FromResult(AppOperationResult.Ok);
    }

    private sealed class NoBackgroundPolicy : IBackgroundAppAccess
    {
        public BackgroundAppMode Get(string packageFamilyName) => BackgroundAppMode.PowerOptimized;
        public bool Set(string packageFamilyName, BackgroundAppMode mode) => true;
    }

    private static WindowsAppsViewModel Page(params InstalledApp[] apps)
    {
        var shell = Substitute.For<IShellServices>();
        shell.When(s => s.QueueBackgroundTask(Arg.Any<IBackgroundTask>(), Arg.Any<Action<bool>>(), Arg.Any<CancellationToken>()))
             .Do(ci =>
             {
                 ci.Arg<IBackgroundTask>().RunAsync(CancellationToken.None).GetAwaiter().GetResult();
                 ci.Arg<Action<bool>>()?.Invoke(true);
             });
        return new WindowsAppsViewModel(shell, new InstalledAppsService([new AppsInMemory(apps)], new NoBackgroundPolicy()));
    }

    private static InstalledApp Win32(string name) =>
        new() { Name = name, Publisher = "Contoso", Version = "1.0", Source = AppSource.Win32, UninstallString = "x.exe" };

    private static InstalledApp Store(string name) =>
        new()
        {
            Name = name, Publisher = "Fabrikam", Version = "2.0", Source = AppSource.Store,
            PackageFullName = $"{name}_2.0_x64__abc", PackageFamilyName = $"{name}_abc",
        };

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1400, Height = 800, Content = view };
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

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Window window) =>
        ((Control)window.Content!).GetSelfAndVisualDescendants().OfType<Control>()
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static NexaGrid Grid(Window window) => Named<NexaGrid>((Control)window.Content!, "WindowsApps_List");

    /// <summary>The ⋯ button on the row drawing <paramref name="item"/>.</summary>
    private static Button RowMenuOf(Window window, InstalledAppItem item) =>
        Grid(window).GetVisualDescendants().OfType<Button>()
            .First(b => b.Classes.Contains("rowMenu") && ReferenceEquals(b.DataContext, item));

    private static MenuItem Entry(ContextMenu menu, string automationId) =>
        menu.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetAutomationId(m) == automationId);

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(WindowsAppsView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(WindowsAppsViewModel));

    [TestMethod]
    public void TheView_CarriesTheIdsItsJourneyAndHelpPageName() => HeadlessShell.Run(() =>
    {
        var page = Page(Win32("Alpha"), Store("Notes"));
        var window = Show(new WindowsAppsView(page));
        CollectionAssert.IsSubsetOf(
            new[] { "WindowsAppsView", "WindowsApps_Refresh", "WindowsApps_List", "WindowsApps_Search", "WindowsApps_RowMenu" },
            Ids(window).ToArray());

        page.ShowAdvancedOptionsCommand.Execute(page.Apps.Single(a => a.IsStore));
        Settle(window);
        CollectionAssert.IsSubsetOf(
            new[] { "WindowsApps_AdvancedPane", "WindowsApps_AdvancedClose", "WindowsApps_BackgroundMode", "WindowsApps_Terminate",
                    "WindowsApps_Repair", "WindowsApps_Reset", "WindowsApps_AddOns", "WindowsApps_RefreshAddOns", "WindowsApps_NoAddOns" },
            Ids(window).ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("windowsapps-sort")]
    public void AHeaderClick_IsHandedToTheRows_WhichOrderThemselves() => HeadlessShell.Run(() =>
    {
        var page = Page(Win32("Bravo"), Win32("Alpha"), Win32("Charlie"));
        var window = Show(new WindowsAppsView(page));
        var grid = Grid(window);
        var name = grid.Columns.First(c => c.SortKey == InstalledAppOrder.Name);

        Assert.AreEqual(System.ComponentModel.ListSortDirection.Ascending, name.SortDirection, "the header says the list opens by name");
        grid.Sort(name);
        Settle(window);

        Assert.IsFalse(page.Rows.SortAscending);
        CollectionAssert.AreEqual(new[] { "Charlie", "Bravo", "Alpha" }, grid.Rows.OfType<InstalledAppItem>().Select(a => a.Name).ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("windowsapps-filter")]
    public void TheFilterBox_NarrowsTheGrid_AndSaysWhenNothingMatches() => HeadlessShell.Run(() =>
    {
        var page = Page(Win32("Contoso Editor"), Win32("Fabrikam Player"));
        var window = Show(new WindowsAppsView(page));
        var box = ((Control)window.Content!).GetVisualDescendants().OfType<SearchBox>().Single();

        box.Text = "contoso";
        Settle(window);
        CollectionAssert.AreEqual(new[] { "Contoso Editor" }, Grid(window).Rows.OfType<InstalledAppItem>().Select(a => a.Name).ToArray());
        Assert.AreEqual("contoso", page.FilterText);

        box.Text = "zzz";
        Settle(window);
        Assert.IsTrue(((Control)window.Content!).GetVisualDescendants().OfType<TextBlock>()
                          .Any(t => t.IsEffectivelyVisible && t.Text == "No application matches the filter."));
        window.Close();
    });

    [TestMethod]
    [CoversNode("windowsapps-rowactions")]
    public void ARowsMenuButton_SelectsItsRow_AndOpensTheMenuWithWhatAppliesToIt() => HeadlessShell.Run(() =>
    {
        var page = Page(Win32("Alpha"), Store("Notes"));
        var window = Show(new WindowsAppsView(page));
        var menu = Grid(window).ContextMenu!;

        var store = page.Apps.Single(a => a.IsStore);
        RowMenuOf(window, store).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Settle(window);

        Assert.AreSame(store, page.SelectedApp, "the menu acts on the row whose ⋯ opened it");
        Assert.IsTrue(menu.IsOpen);
        Assert.IsTrue(Entry(menu, "WindowsApps_AdvancedOptions").IsVisible);
        Assert.IsTrue(Entry(menu, "WindowsApps_ShowMove").IsVisible);
        Assert.IsFalse(Entry(menu, "WindowsApps_Modify").IsVisible, "a Store package has no installer to reopen");
        menu.Close();
        Settle(window);

        var win32 = page.Apps.Single(a => !a.IsStore);
        RowMenuOf(window, win32).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Settle(window);
        Assert.AreSame(win32, page.SelectedApp);
        Assert.IsFalse(Entry(menu, "WindowsApps_AdvancedOptions").IsVisible, "a Win32 program has no package options");
        Assert.IsTrue(Entry(menu, "WindowsApps_Uninstall").IsVisible);
        menu.Close();
        window.Close();
    });

    [TestMethod]
    [CoversNode("windowsapps-rowactions")]
    public void ARightClick_SelectsTheRowUnderIt_AndOverNoRowOpensNothing() => HeadlessShell.Run(() =>
    {
        var page = Page(Win32("Alpha"), Win32("Bravo"));
        var window = Show(new WindowsAppsView(page));
        var grid = Grid(window);
        var cell = grid.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.IsEffectivelyVisible && t.DataContext is InstalledAppItem { Name: "Bravo" });

        cell.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent, Source = cell });
        Settle(window);
        Assert.AreEqual("Bravo", page.SelectedApp?.Name, "the menu acts on the row it was opened over");
        grid.ContextMenu?.Close();

        page.SelectedApp = null;
        Settle(window);
        var asked = new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent, Source = grid };
        grid.RaiseEvent(asked);
        Assert.IsTrue(asked.Handled, "with no row to act on there is no menu to open");
        window.Close();
    });

    [TestMethod]
    [CoversNode("windowsapps-advanced")]
    public void ThePanesColumn_OpensWithThePane_AndClosesToNothing() => HeadlessShell.Run(() =>
    {
        var page = Page(Win32("Alpha"), Store("Notes"));
        var window = Show(new WindowsAppsView(page));
        var pane = ((Control)window.Content!).GetVisualDescendants().OfType<AppAdvancedOptionsPane>().Single();
        var column = ((Grid)pane.Parent!.Parent!).ColumnDefinitions[^1];

        Assert.AreEqual(0, column.Width.Value, "no pane, no band beside the list");
        page.ShowAdvancedOptionsCommand.Execute(page.Apps.Single(a => a.IsStore));
        Settle(window);
        Assert.IsTrue(pane.IsEffectivelyVisible);
        Assert.IsTrue(column.Width.Value >= 280);

        page.CloseAdvancedOptionsCommand.Execute(null);
        Settle(window);
        Assert.AreEqual(0, column.Width.Value);
        window.Close();
    });
}
