using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;

using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using LibGit2Sharp;

using Nexaflow.Features.Common;
using Nexaflow.Features.Git;
using Nexaflow.Features.Git.Models;
using Nexaflow.Features.Git.Services;
using Nexaflow.Features.Git.Theming;
using Nexaflow.Features.Git.ViewModels;
using Nexaflow.Features.Git.Views;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The Git bar as the Avalonia shell draws it, on the shell's own application and themes: it reads the repository when shown,
/// carries every AutomationId its journey names — the worktree and git-manager controls only where they apply — paints each
/// status run with the theme brush its tone names, lists the local branches in the branch button's menu with the checked-out
/// one checked, shows an action's outcome in its own colour, and draws git's mark from the dictionary its theme contribution
/// names.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("git-viewlet")]
public class GitViewTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("gitview").FullName;

    [TestCleanup]
    public void End()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(_folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);   // .git/objects are read-only
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException) { }
    }

    /// <summary>A repository with one commit on main, a second branch, and an untracked file.</summary>
    private string Repo()
    {
        Repository.Init(_folder, isBare: false);
        using var repo = new Repository(_folder);

        File.WriteAllText(System.IO.Path.Combine(_folder, "readme.md"), "# view");
        Commands.Stage(repo, "readme.md");
        var who = new Signature("Tester", "test@example.com", DateTimeOffset.Now);
        repo.Commit("initial", who, who);
        if (repo.Head.FriendlyName != "main") repo.Branches.Rename(repo.Head, "main");   // libgit2 names the first branch master
        repo.CreateBranch("feature/view");
        File.WriteAllText(System.IO.Path.Combine(_folder, "scratch.txt"), "untracked");
        return _folder;
    }

    private static GitViewletViewModel Model(string folder, string gitManagerPath = "") =>
        new(new GitOptions { GitManagerPath = gitManagerPath }, Substitute.For<IShellServices>(), VirtualFileSystem.Instance, folder);

    private static Window Show(Control view)
    {
        var themes = new ThemeManager(Application.Current!);
        themes.Apply(ThemeOption.Dark);
        themes.ApplyContributions(new GitThemeContribution().ResourceDictionaryUris);
        var window = new Window { Width = 900, Height = 60, Content = view };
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
        for (var turn = 0; turn < 100 && !done(); turn++)
        {
            await Task.Delay(10);
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    /// <summary>The bar over <paramref name="folder"/>, shown and read.</summary>
    private static async Task<(GitViewletViewModel Model, GitViewletView View, Window Window)> OpenAsync(string folder, string gitManagerPath = "")
    {
        var model = Model(folder, gitManagerPath);
        var view = new GitViewletView(model);
        var window = Show(view);
        await Until(window, () => !model.IsBusy && model.Branches.Count > 0, "showing the bar reads the repository");
        return (model, view, window);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static IBrush Token(Control view, string key) =>
        view.TryFindResource(key, view.ActualThemeVariant, out var found) && found is IBrush brush
            ? brush
            : throw new AssertFailedException($"the theme holds no brush '{key}'");

    [TestMethod]
    public void TheView_DrawsTheBar() =>
        CollectionAssert.Contains(typeof(GitViewletView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(GitViewletViewModel));

    [TestMethod]
    [CoversNode("git-ui")]
    public void TheView_CarriesTheIdsItsJourneyNames_TheWorktreeAndManagerControlsOnlyWhereTheyApply() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync(Repo());

        CollectionAssert.IsSubsetOf(
            new[] { "Git_Viewlet", "Git_BranchButton", "Git_PullButton", "Git_LastCommitLine", "Git_StatusLine" },
            Ids(view).ToArray());
        foreach (var hidden in new[] { "Git_WorktreeBadge", "Git_RemoveWorktreeButton", "Git_ManagerButton", "Git_ActionResult" })
            Assert.IsFalse(Ids(view).Contains(hidden), $"{hidden} shows on a main checkout with nothing to report");

        var (_, withManager, managerWindow) = await OpenAsync(_folder, gitManagerPath: @"C:\Tools\gitui.exe");
        Assert.IsTrue(Ids(withManager).Contains("Git_ManagerButton"), "a configured git manager is offered");

        managerWindow.Close();
        window.Close();
    });

    [TestMethod]
    [CoversNode("git-worktree-badge")]
    public void AWorktree_ShowsItsBadge_WithItsExplanation_AndItsRemoveControl() => HeadlessShell.RunAsync(async () =>
    {
        var (model, view, window) = await OpenAsync(Repo());

        model.ApplyWorktree(new GitWorktreeInfo("feature-x", "feature-x", "feature/x", false, "origin/feature/x",
                                                true, 0, true, "main", true, 0, 0, false));
        Settle(window);

        Assert.IsTrue(Ids(view).IsSupersetOf(["Git_WorktreeBadge", "Git_RemoveWorktreeButton"]));
        StringAssert.StartsWith((string?)ToolTip.GetTip(Named<Border>(view, "Git_WorktreeBadge")), "Linked git worktree");
        window.Close();
    });

    [TestMethod]
    [CoversNode("git-status-line")]
    public void EachStatusRun_IsPaintedWithTheBrushItsToneNames() => HeadlessShell.RunAsync(async () =>
    {
        var (model, view, window) = await OpenAsync(Repo());

        model.ApplyStatus(new GitStatus("main", null, 1, 0,
            [new GitFileChange("a", "M")], [new GitFileChange("b", "M")], ["c"], "abc1234", "initial", DateTimeOffset.Now, ["main"]));
        model.ApplyWorktree(new GitWorktreeInfo("x", "x", "x", false, null, false, 0, false, null, false, 0, 0, IsBroken: true));
        Settle(window);

        var runs = Named<ItemsControl>(view, "Git_StatusLine").GetVisualDescendants().OfType<TextBlock>()
                                                              .ToDictionary(t => t.Text!, t => t.Foreground);
        Assert.AreSame(Token(view, "SuccessBrush"),   runs["1 staged"]);
        Assert.AreSame(Token(view, "WarningBrush"),   runs["1 modified"]);
        Assert.AreSame(Token(view, "TextBrush"),      runs["1 untracked"]);
        Assert.AreSame(Token(view, "TextMutedBrush"), runs["↑1"]);
        Assert.AreSame(Token(view, "DangerBrush"),    runs.Single(r => r.Key.StartsWith("broken remnant")).Value);
        window.Close();
    });

    [TestMethod]
    [CoversNode("git-branch-picker")]
    public void TheBranchButton_DropsEveryLocalBranch_TheCheckedOutOneChecked_AndPickingOneSwitches() => HeadlessShell.RunAsync(async () =>
    {
        var (model, view, window) = await OpenAsync(Repo());
        var button = Named<Button>(view, "Git_BranchButton");
        var menu = (MenuFlyout)button.Flyout!;

        ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(button)).Invoke();
        await Until(window, () => menu.IsOpen, "pressing the branch button drops its menu");

        var entries = menu.Popup.Child!.GetSelfAndVisualDescendants().OfType<MenuItem>().ToList();
        CollectionAssert.AreEquivalent(new[] { "main", "feature/view" }, entries.Select(e => (string)e.Header!).ToArray());
        Assert.IsTrue(entries.All(e => AutomationProperties.GetAutomationId(e) == "Git_BranchChoice"));
        bool Ticked(MenuItem entry) => entry.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "✓" && t.IsEffectivelyVisible);
        Assert.IsTrue(Ticked(entries.Single(e => (string)e.Header! == "main")), "the branch HEAD is on is ticked");
        Assert.IsFalse(Ticked(entries.Single(e => (string)e.Header! == "feature/view")));
        Assert.IsTrue(entries.All(e => e.ToggleType == MenuItemToggleType.None),
            "an entry is a command an automation client invokes, not a toggle it would flip without switching");
        Assert.IsFalse(entries.Single(e => (string)e.Header! == "main").IsEffectivelyEnabled, "switching to it would do nothing");

        ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(entries.Single(e => (string)e.Header! == "feature/view"))).Invoke();
        await Until(window, () => model.CheckedOutBranch == "feature/view" && !model.IsBusy, "picking a branch checks it out");
        Assert.AreEqual("feature/view", model.BranchName);
        window.Close();
    });

    [TestMethod]
    [CoversNode("git-pull-result")]
    public void AnOutcome_ShowsInTheColourOfItsSuccess_AndAPullWithNoRemoteFailsCleanly() => HeadlessShell.RunAsync(async () =>
    {
        var (model, view, window) = await OpenAsync(Repo());
        var result = Named<TextBlock>(view, "Git_ActionResult");

        model.SetActionResult("Already up to date", success: true);
        Settle(window);
        Assert.IsTrue(result.IsVisible);
        Assert.AreSame(Token(view, "TextMutedBrush"), result.Foreground);

        await model.PullCommand.ExecuteAsync(null);
        Settle(window);
        Assert.IsTrue(result.IsVisible, "a failed pull reports");
        Assert.IsTrue(model.ActionResultIsError);
        Assert.AreSame(Token(view, "DangerBrush"), result.Foreground);
        Assert.AreEqual("Pull", model.PullCaption, "the button reads Pull again once the pull is over");
        window.Close();
    });

    [TestMethod]
    public void TheThemeContribution_NamesADictionaryHoldingEveryLogoToken_AsABrush()
    {
        var tokens = (ResourceDictionary)AvaloniaXamlLoader.Load(new GitThemeContribution().ResourceDictionaryUris.Single());

        foreach (var key in new[] { "Git.LogoFill", "Git.LogoSurface", "Git.LogoBorder" })
            Assert.IsInstanceOfType<ISolidColorBrush>(tokens[key], $"'{key}' is a brush the theme contribution ships");
    }

    [TestMethod]
    public void GitsMark_IsPaintedWithItsToken_InsideItsStrip() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync(Repo());

        var mark = view.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
        Assert.AreSame(Token(view, "Git.LogoFill"), mark.Fill);

        var drawn = mark.Data!.Bounds;
        Assert.IsTrue(drawn.Width > 80 && drawn.X >= 0 && drawn.Y >= 0 && drawn.Right <= 110 && drawn.Bottom <= 110,
            $"the mark is turned upright inside its 110-unit square, not left as drawn (58 wide) or off it: {drawn}");
        window.Close();
    });

    [TestMethod]
    public void TheView_HardCodesNoColour()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(System.IO.Path.Combine(root.FullName, "Nexaflow.slnx"))) root = root.Parent;
        Assert.IsNotNull(root, "the repository root is above the test output");

        var xaml = File.ReadAllText(System.IO.Path.Combine(root.FullName, "src", "Nexaflow.Features", "Nexaflow.Features.Git", "Views", "GitViewletView.axaml"));
        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(xaml, @"=""#[0-9A-Fa-f]{6,8}"""),
            "the Git bar must not hard-code a colour — see docs/theming.md");
    }
}
