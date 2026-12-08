using System.IO;
using FlaUI.Core.AutomationElements;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Dotnet.UI;

/// <summary>
/// End-to-end UI journeys for the .NET folder viewlet, driven through the real shell.
/// <list type="bullet">
///   <item>A solution at the folder root with its projects in <em>subfolders</em>, so the folder scan finds exactly one target (the
///         solution): the open-in-default-app button must be there although there is no target to pick, and Run must resolve the
///         solution to its one runnable project.</item>
///   <item>Two projects side by side: the target picker offers both and picking one makes it the target.</item>
///   <item>A solution with two runnable projects: the caret beside Run offers both.</item>
/// </list>
/// The three are steps of one journey, one launch of the app. Verbs are never invoked — a real dotnet build in a UI test would be slow and machine-dependent; the commands themselves are
/// unit-tested in DotnetViewletViewModelTests.
/// Requires an interactive desktop session — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("dotnet-ui")]
public class DotnetViewletJourneyTests : UiJourneyTestBase
{
    private const string GuiApp = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>WinExe</OutputType></PropertyGroup></Project>";
    private const string Library = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup/></Project>";

    private readonly List<string> _folders = [];

    /// <summary>A folder holding <paramref name="files"/>, each a relative path and its content.</summary>
    private string FolderOf(params (string Path, string Content)[] files)
    {
        var folder = Path.Combine(TestTemp.Root, "nexadotnetui_" + Guid.NewGuid().ToString("N"));
        _folders.Add(folder);
        foreach (var (relative, content) in files)
        {
            var path = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
        return folder;
    }

    [TestCleanup]
    public void RemoveFolders()
    {
        foreach (var folder in _folders)
            try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); } catch { }
    }

    /// <summary>The viewlet, once the browser shows <paramref name="folder"/>; null (and a failure noted) when it never appears.</summary>
    private AutomationElement? ViewletFor(string folder)
    {
        NavigateFileBrowserTo(folder);
        var viewlet = WaitForId("Dotnet_Viewlet", 10);
        Check("The .NET viewlet appears for a folder holding a .NET target", () => viewlet is not null);
        return viewlet;
    }

    /// <summary>Whether the viewlet shows <paramref name="text"/> — the target it names, say — anywhere inside it.</summary>
    private static bool Shows(AutomationElement viewlet, string text) =>
        viewlet.FindFirstDescendant(cf => cf.ByName(text)) is not null;

    /// <summary>The app's menu items named <paramref name="name"/>, in whichever of its windows a menu is open — an Avalonia flyout is a
    /// window of its own, not a WPF popup.</summary>
    private List<AutomationElement> MenuItemsNamed(string name) =>
        Automation.GetDesktop()
            .FindAllChildren(cf => cf.ByProcessId(App.ProcessId))
            .SelectMany(w => w.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.MenuItem)))
            .Where(m => m.Name == name)
            .ToList();

    /// <summary>Whether an open menu offers <paramref name="name"/>, waiting a little for it to open.</summary>
    private bool MenuOffers(string name) => WaitForFs(() => MenuItemsNamed(name).Count > 0);

    /// <summary>Clicks the open menu's item <paramref name="name"/> — an Avalonia menu item offers UI Automation no Invoke, so it is
    /// clicked as a person would — and says whether the menu then closed.</summary>
    private bool ClickMenuItem(string name)
    {
        if (MenuItemsNamed(name).FirstOrDefault() is not { } item) return false;
        item.Click();
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
        return WaitForFs(() => MenuItemsNamed(name).Count == 0);
    }

    [TestMethod]
    [TestCategory("UI")]
    public void Dotnet_Controls_RespondInOnePass()
    {
        RunStep("A solution with one target", OneSolution);
        RunStep("Two projects: the target picker", TwoProjects);
        RunStep("Two runnable projects: the startup picker", TwoRunnableProjects);

        AssertJourney();
    }

    private void OneSolution()
    {
        // One runnable project (App), one library that must never be offered as a run target.
        var viewlet = ViewletFor(FolderOf(
            ("App/App.csproj", GuiApp),
            ("Lib/Lib.csproj", Library),
            ("My.slnx", """<Solution><Project Path="App/App.csproj" /><Project Path="Lib/Lib.csproj" /></Solution>""")));
        if (viewlet is null) return;

        // Single target → the caret picker is hidden and the solution is named instead, but the open button must still be there.
        Check("Target picker hidden — there is one target", () => viewlet.FindFirstDescendant(cf => cf.ByAutomationId("Dotnet_TargetButton")) is null);
        Check("The one target is named", () => Shows(viewlet, "My.slnx"));
        var open = CheckPresent("Open target", "Dotnet_OpenTargetButton");
        Check("Open target is enabled — there is a target", () => open is { IsEnabled: true });

        // The solution resolved to App.csproj; Lib is a library and is never a run target.
        var run = CheckPresent("Run", "Dotnet_RunButton");
        Check("Run is enabled — the solution resolved to a runnable startup project",
              () => run is { IsEnabled: true });

        // Every verb button is reachable and enabled once a target is selected.
        foreach (var (label, id) in new[]
                 {
                     ("Restore", "Dotnet_RestoreButton"), ("Build", "Dotnet_BuildButton"),
                     ("Test",    "Dotnet_TestButton"),    ("Clean", "Dotnet_CleanButton"),
                 })
        {
            var button = CheckPresent(label, id);
            Check($"{label} is enabled", () => button is { IsEnabled: true });
        }

        // Only one runnable project, so there is no choice to offer. A hidden element is absent from the automation tree
        // entirely, so a direct lookup (not WaitForId) is the right probe.
        Check("Startup caret hidden when only one project is runnable",
              () => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Dotnet_StartupButton")) is null);

        // Idle: nothing is running, so the progress strip (and its Stop button) is hidden.
        Check("Stop is hidden while idle",
              () => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Dotnet_StopButton")) is null);
    }

    private void TwoProjects()
    {
        var viewlet = ViewletFor(FolderOf(("Alpha.csproj", GuiApp), ("Beta.csproj", Library)));
        if (viewlet is null) return;

        // Two targets, no solution: the first is selected and the picker names it.
        Check("The first project is the target", () => Shows(viewlet, "Alpha.csproj") && !Shows(viewlet, "Beta.csproj"));

        CheckInvoke("Open the target picker", "Dotnet_TargetButton");
        Check("The picker offers both projects", () => MenuOffers("Alpha.csproj") && MenuOffers("Beta.csproj"));
        Check("Picking the other closes the menu", () => ClickMenuItem("Beta.csproj"));
        Check("The picked project is the target", () => WaitForFs(() => Shows(viewlet, "Beta.csproj")) && !Shows(viewlet, "Alpha.csproj"));
        Check("The verbs act on the picked project", () => viewlet.FindFirstDescendant(cf => cf.ByAutomationId("Dotnet_BuildButton")) is { IsEnabled: true });
    }

    private void TwoRunnableProjects()
    {
        var viewlet = ViewletFor(FolderOf(
            ("App/App.csproj", GuiApp),
            ("Tool/Tool.csproj", GuiApp),
            ("My.slnx", """<Solution><Project Path="App/App.csproj" /><Project Path="Tool/Tool.csproj" /></Solution>""")));
        if (viewlet is null) return;

        CheckInvoke("Open the startup project picker", "Dotnet_StartupButton");
        Check("The picker offers each runnable project", () => MenuOffers("App.csproj") && MenuOffers("Tool.csproj"));
        Check("Picking one closes the menu", () => ClickMenuItem("Tool.csproj"));
        Check("Run stays enabled — the picked project runs", () => viewlet.FindFirstDescendant(cf => cf.ByAutomationId("Dotnet_RunButton")) is { IsEnabled: true });
    }
}
