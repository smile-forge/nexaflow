using System.IO;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Nexaflow.Tests.Features.Git.UI;

/// <summary>
/// The one UI journey for the Git viewlet: opens a real repository in the file browser and drives every
/// interactive control of the bar in a single pass, so the ~20 s app launch is paid once. Per-control
/// assertions live in <c>GitViewletViewModelTests</c>; this proves the wiring holds end to end.
/// <para>
/// Checks are soft (<see cref="UiJourneyTestBase.CheckPresent"/> / <see cref="UiJourneyTestBase.CheckInvoke"/>),
/// so one broken control still reports the rest.
/// </para>
/// Requires an interactive desktop session — run with <c>--filter "TestCategory=UI"</c>.
/// </summary>
[TestClass]
[CoversNode("git-ui")]
public class GitJourneyTests : UiJourneyTestBase
{
    /// <summary>A real repository with one commit, a second branch and an uncommitted file, so the branch
    /// picker has a choice and the status/last-commit lines have something to render. Built into the sample
    /// corpus, not here: making one needs a git library, and a journey that linked it would be preparing its
    /// input with the same code the viewlet reads it with. The journey opens its own copy: git refuses a
    /// repository another account owns — the corpus is the host's, and Windows Sandbox runs the app as its own
    /// user — and a copy can have its branch switched without changing the corpus for the next run.</summary>
    private static string RepoFolder()
    {
        var copy = TestTemp.CreateSubdirectory("git-journey").FullName;
        RequiredFixture.CopyInto("git-repo", copy, "GitUiFixtureTests in Nexaflow.Tests.Features");
        return copy;
    }

    [TestMethod]
    [TestCategory("UI")]
    public void Git_Controls_RespondInOnePass()
    {
        NavigateFileBrowserTo(RepoFolder());

        Assert.IsNotNull(WaitForId("Git_Viewlet", 15),
            "The Git viewlet did not appear for a folder holding a repository.");

        // Displays — present and populated by the first refresh.
        CheckPresent("Status line", "Git_StatusLine");
        CheckPresent("Last commit line", "Git_LastCommitLine");

        // The branch picker drops a menu of the local branches; Escape closes it, and picking the other one checks it out.
        Check("Branch button names the checked-out branch", () => WaitForFs(() => WaitForId("Git_BranchButton", 1)?.Name == "main", 8));
        CheckInvoke("Branch picker", "Git_BranchButton");
        Check("Branch menu lists the branches", () => WaitForFs(() => BranchChoices() is var names
                                                                      && names.Contains("main") && names.Contains("feature/journey")));
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Wait.UntilInputIsProcessed();
        Check("Escape closes the branch menu", () => NoMenuOpen());

        CheckInvoke("Branch picker reopens", "Git_BranchButton");
        Check("Picking a branch checks it out", () => PickBranch("feature/journey")
                                                      && WaitForFs(() => WaitForId("Git_BranchButton", 1)?.Name == "feature/journey", 8));
        Check("Branch picker stays interactive", () => WaitForId("Git_BranchButton", 3) is { IsEnabled: true });

        // Pull against a repo with no remote fails cleanly and reports in the result line rather than throwing.
        CheckInvoke("Pull", "Git_PullButton", seconds: 8);
        Check("Pull reported an outcome", () => WaitForId("Git_ActionResult", 6) is not null);
        Check("Pull re-enables", () => WaitForId("Git_PullButton", 8) is { IsEnabled: true });

        // A main checkout is not a worktree: the badge and Remove control are hidden, so they are absent
        // from the automation tree entirely — a direct lookup is the right probe, not a wait.
        Check("Worktree badge hidden on a main checkout",
              () => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Git_WorktreeBadge")) is null);
        Check("Remove-worktree hidden on a main checkout",
              () => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Git_RemoveWorktreeButton")) is null);

        // No git manager is configured in a fresh profile, so the Open button is hidden too.
        Check("Open-in-git-manager hidden without a configured application",
              () => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Git_ManagerButton")) is null);

        AssertJourney();
    }

    /// <summary>The names of the branch menu's entries now open, found by their AutomationId in any of the app's windows —
    /// the menu drops in a popup window of its own.</summary>
    private HashSet<string> BranchChoices() =>
        Automation.GetDesktop()
                  .FindAllChildren(cf => cf.ByProcessId(App.ProcessId))
                  .SelectMany(w => w.FindAllDescendants(cf => cf.ByAutomationId("Git_BranchChoice")))
                  .Select(e => e.Name)
                  .ToHashSet();

    /// <summary>Presses the open branch menu's entry for <paramref name="branch"/>. Avalonia's menu entries offer UI
    /// Automation no Invoke pattern, so the entry is clicked as a person would, wherever it lacks one.</summary>
    private bool PickBranch(string branch)
    {
        var entry = WaitFor(() => Automation.GetDesktop()
                                            .FindAllChildren(cf => cf.ByProcessId(App.ProcessId))
                                            .SelectMany(w => w.FindAllDescendants(cf => cf.ByAutomationId("Git_BranchChoice")))
                                            .FirstOrDefault(e => e.Name == branch), 4);
        if (entry is null) return false;
        if (entry.Patterns.Invoke.PatternOrDefault is { } invoke) invoke.Invoke();
        else entry.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
