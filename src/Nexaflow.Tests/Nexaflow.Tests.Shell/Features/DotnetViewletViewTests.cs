using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Dotnet.ViewModels;
using Nexaflow.Features.Dotnet.Views;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The .NET folder viewlet as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names
/// carries its AutomationId and shows only when it has something to do, the target picker's menu offers each target with the one in
/// use marked and picking one uses it, the startup picker offers each runnable project, the running strip shows Stop and counts its
/// dots only until the verb writes, and the status glyph takes the colour of how the verb ended.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("dotnet-viewlet")]
public class DotnetViewletViewTests
{
    private const string GuiApp  = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><OutputType>WinExe</OutputType></PropertyGroup></Project>";
    private const string Library = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup/></Project>";

    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("dotnetviewlet").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>The test's folder holding <paramref name="files"/>, each a relative path and its content.</summary>
    private string FolderOf(params (string Path, string Content)[] files)
    {
        foreach (var (relative, content) in files)
        {
            var path = Path.Combine(_folder, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
        return _folder;
    }

    private static DotnetViewletViewModel Viewlet(string folder) =>
        new(Substitute.For<IShellServices>(), VirtualFileSystem.Instance, folder);

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1000, Height = 80, Content = view };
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

    /// <summary>Turns the dispatcher until <paramref name="done"/> holds — so many turns of it, not so much time.</summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var turn = 0; turn < 50 && !done(); turn++)
        {
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static bool Shows(Control root, string text) =>
        root.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

    /// <summary>Drops the menu of the button <paramref name="automationId"/> names, and gives its entries.</summary>
    private static async Task<List<MenuItem>> Drop(Window window, Control view, string automationId)
    {
        var button = Named<Button>(view, automationId);
        var flyout = (MenuFlyout)button.Flyout!;
        flyout.ShowAt(button);
        await Until(window, () => flyout.IsOpen, $"{automationId} drops its menu");
        return flyout.Popup.Child!.GetSelfAndVisualDescendants().OfType<MenuItem>().ToList();
    }

    [TestMethod]
    public void TheView_DrawsTheViewlet() =>
        CollectionAssert.Contains(typeof(DotnetViewletView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(DotnetViewletViewModel));

    [TestMethod]
    [CoversNode("dotnet-ui")]
    public void ASolution_ShowsItsVerbs_AndOnlyTheControlsWithSomethingToDo() => HeadlessShell.RunAsync(() =>
    {
        var viewlet = Viewlet(FolderOf(
            ("App/App.csproj", GuiApp), ("Lib/Lib.csproj", Library),
            ("My.slnx", """<Solution><Project Path="App/App.csproj" /><Project Path="Lib/Lib.csproj" /></Solution>""")));
        var view   = new DotnetViewletView(viewlet);
        var window = Show(view);

        CollectionAssert.IsSubsetOf(new[]
        {
            "Dotnet_Viewlet", "Dotnet_OpenTargetButton", "Dotnet_RestoreButton", "Dotnet_BuildButton", "Dotnet_RunButton",
            "Dotnet_TestButton", "Dotnet_CleanButton",
        }, Ids(view).ToArray());
        Assert.IsFalse(Ids(view).Contains("Dotnet_TargetButton"), "one target: named, not offered");
        Assert.IsFalse(Ids(view).Contains("Dotnet_StartupButton"), "one runnable project: nothing to choose");
        Assert.IsFalse(Ids(view).Contains("Dotnet_StopButton"), "nothing runs, so there is nothing to stop");
        Assert.IsTrue(Shows(view, "My.slnx"), "the one target is named");
        Assert.IsTrue(Named<Button>(view, "Dotnet_RunButton").IsEffectivelyEnabled, "the solution runs its one runnable project");

        window.Close();
        return Task.CompletedTask;
    });

    [TestMethod]
    [CoversNode("dotnet-target-picker")]
    public void TheTargetPicker_OffersEachTarget_TheOneInUseMarked_AndPickingOneUsesIt() => HeadlessShell.RunAsync(async () =>
    {
        var viewlet = Viewlet(FolderOf(("Alpha.csproj", GuiApp), ("Beta.csproj", Library)));
        var view    = new DotnetViewletView(viewlet);
        var window  = Show(view);

        Assert.IsTrue(Ids(view).Contains("Dotnet_TargetButton"), "two targets: a choice to offer");

        var items = await Drop(window, view, "Dotnet_TargetButton");
        CollectionAssert.AreEqual(new[] { "Alpha.csproj", "Beta.csproj" }, items.Select(i => i.Header as string).ToArray());
        Assert.IsTrue(items.All(i => i.ToggleType == MenuItemToggleType.Radio), "one of several, so each is a radio entry");
        CollectionAssert.AreEqual(new[] { true, false }, items.Select(i => i.IsChecked).ToArray(), "the one in use is marked");

        items[1].Command!.Execute(items[1].CommandParameter);
        Settle(window);
        viewlet.CancelPending();

        Assert.AreEqual("Beta.csproj", viewlet.SelectedTarget?.DisplayName);
        Assert.IsTrue(Shows(view, "Beta.csproj"), "the picker names the target picked");
        CollectionAssert.AreEqual(new[] { false, true }, items.Select(i => i.IsChecked).ToArray(), "and the mark moves with it");
        Assert.IsTrue(Named<Button>(view, "Dotnet_BuildButton").IsEffectivelyEnabled, "the verbs act on the target picked");

        window.Close();
    });

    [TestMethod]
    [CoversNode("dotnet-startup-picker")]
    public void TheStartupPicker_OffersEachRunnableProject() => HeadlessShell.RunAsync(async () =>
    {
        var viewlet = Viewlet(FolderOf(
            ("App/App.csproj", GuiApp), ("Tool/Tool.csproj", GuiApp),
            ("My.slnx", """<Solution><Project Path="App/App.csproj" /><Project Path="Tool/Tool.csproj" /></Solution>""")));
        var view   = new DotnetViewletView(viewlet);
        var window = Show(view);

        var items = await Drop(window, view, "Dotnet_StartupButton");
        CollectionAssert.AreEquivalent(new[] { "App.csproj", "Tool.csproj" }, items.Select(i => i.Header as string).ToArray());
        Assert.AreEqual(viewlet.StartupProject?.DisplayName, items.Single(i => i.IsChecked).Header as string,
                        "the project Run launches is marked");

        window.Close();
    });

    [TestMethod]
    [CoversNode("dotnet-progress")]
    public void WhileAVerbRuns_StopShows_AndTheDotsCountOnlyUntilItWrites() => HeadlessShell.RunAsync(() =>
    {
        var viewlet = Viewlet(FolderOf(("App.csproj", GuiApp)));
        var view    = new DotnetViewletView(viewlet);
        var window  = Show(view);
        var dots    = view.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("dots"));

        viewlet.IsBusy = true;
        viewlet.RunningLabel = "Building";
        Settle(window);
        Assert.IsTrue(Ids(view).Contains("Dotnet_StopButton"), "a running verb can be stopped");
        Assert.IsTrue(Named<Button>(view, "Dotnet_StopButton").IsEffectivelyEnabled);
        Assert.IsTrue(Shows(view, "Building"));
        Assert.IsTrue(dots.Classes.Contains("waiting"), "nothing written yet: the dots count");

        viewlet.ProgressDetail = "Determining projects to restore...";
        Settle(window);
        Assert.IsFalse(dots.Classes.Contains("waiting"), "a line says it is alive: the dots stand still");
        Assert.IsTrue(Shows(view, "Determining projects to restore..."));

        viewlet.IsBusy = false;
        Settle(window);
        Assert.IsFalse(Ids(view).Contains("Dotnet_StopButton"));

        window.Close();
        return Task.CompletedTask;
    });

    [TestMethod]
    [CoversNode("dotnet-progress")]
    public void TheStatusGlyph_TakesTheColourOfHowTheVerbEnded() => HeadlessShell.RunAsync(() =>
    {
        var viewlet = Viewlet(FolderOf(("App.csproj", GuiApp)));
        var view    = new DotnetViewletView(viewlet);
        var window  = Show(view);
        var glyph   = view.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("status"));

        IBrush? Brush(string key) => view.TryFindResource(key, view.ActualThemeVariant, out var found) ? found as IBrush : null;

        viewlet.Outcome = VerbOutcome.Succeeded;
        Settle(window);
        Assert.AreEqual("✓", glyph.Text);
        Assert.AreEqual(Brush("SuccessBrush"), glyph.Foreground);

        viewlet.Outcome = VerbOutcome.Failed;
        Settle(window);
        Assert.AreEqual("✗", glyph.Text);
        Assert.AreEqual(Brush("DangerBrush"), glyph.Foreground);

        window.Close();
        return Task.CompletedTask;
    });
}
