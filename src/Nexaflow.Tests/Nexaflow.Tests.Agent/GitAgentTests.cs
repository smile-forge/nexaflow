using System.Text.Json.Nodes;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the file pane over a repository, with the tools the Git viewlet adds: each asked of a repository of the test's own
/// (<see cref="GitFixture"/>), which every one of them leaves as it was. Its remote is a folder, so no forge is asked.
/// </summary>
[TestClass]
[DoNotParallelize]
public class GitAgentTests
{
    private const string Viewlet = "tool:viewlet:GitViewletViewModel/";

    private static void On(Func<OpenedPage, string, Task> body)
    {
        var folder = GitFixture.Create();
        var before = GitFixture.State(folder);
        AgentTest.OnUi(PageSamples.GitRepository(folder), page => body(page, folder));
        Assert.AreEqual(before, GitFixture.State(folder), "reading a repository changes nothing in it");
    }

    private static void Answers(string tool, JsonObject? arguments, params string[] expected) => On(async (page, _) =>
    {
        var answer = await page.AnsweredAsync(tool, arguments);
        foreach (var part in expected) StringAssert.Contains(answer, part);
    });

    [TestMethod]
    [AgentCovers("open:viewlet:GitViewletViewModel")]
    [CoversNode("git-ai-context")]
    public void TheModelIsToldWhereTheRepositoryStands() => On(async (page, _) =>
    {
        var viewlet = page.Viewlet("GitViewletViewModel");
        await page.SettleUntilAsync(() => viewlet.GetContext()?.Contains("on 'main'") == true, "the repository is read");
        var asked = await page.AskAsync("Where does this repository stand?", ModelPlays.Answering("On main."));

        var told = viewlet.GetContext()!;
        StringAssert.Contains(asked.Instructions(), told.Trim(), "what the viewlet says of the repository, whole");
        StringAssert.Contains(told, "1 staged, 1 modified, 1 untracked");
        StringAssert.Contains(told, "Merge pull request #7");
    });

    [TestMethod]
    [AgentCovers(Viewlet + "git_status")]
    [CoversNode("git-ai-act-git-status")]
    public void Status_NamesEachChangeByWhereItIs() => Answers("git_status", null, "On branch main", "new.txt", "widgets.txt", "scratch.txt");

    [TestMethod]
    [AgentCovers(Viewlet + "git_log")]
    [CoversNode("git-ai-act-git-log")]
    public void Log_GivesTheCommits() =>
        Answers("git_log", new JsonObject { ["count"] = 10 }, "Merge pull request #7", "Polish the widgets", GitFixture.SecondSubject, "Add the widget list");

    [TestMethod]
    [AgentCovers(Viewlet + "git_diff")]
    [AgentCovers("ai:git-ai-act-git-diff-refs")]
    [CoversNode("git-ai-act-git-diff")]
    public void Diff_GivesWhatIsNotYetCommitted_OnlyWhatIsStaged_OrWhatCameBetweenTwoPoints() => On(async (page, _) =>
    {
        var all     = await page.AnsweredAsync("git_diff");
        var staged  = await page.AnsweredAsync("git_diff", new JsonObject { ["staged"] = true });
        var between = await page.AnsweredAsync("git_diff", new JsonObject { ["from"] = "v1.0.0", ["to"] = "main" });

        StringAssert.Contains(all, "+cog");
        StringAssert.Contains(all, "+fresh");
        StringAssert.Contains(staged, "+fresh");
        Assert.IsFalse(staged.Contains("+cog"), "what is not staged is not in the staged diff");
        StringAssert.Contains(between, "polish.txt");
        Assert.IsFalse(between.Contains("scratch.txt"));
    });

    [TestMethod]
    [AgentCovers(Viewlet + "git_branches")]
    [CoversNode("git-ai-act-git-branches")]
    public void Branches_NamesEachBranch() => Answers("git_branches", null, "main", "feature/paint", "feature/polish");

    [TestMethod]
    [AgentCovers(Viewlet + "git_show")]
    [CoversNode("git-ai-act-git-show")]
    public void Show_GivesACommit() =>
        Answers("git_show", new JsonObject { ["commit"] = "v1.0.0" }, "Add the widget list", "Ada Contoso", "widgets.txt");

    [TestMethod]
    [AgentCovers(Viewlet + "git_remotes")]
    [CoversNode("git-ai-act-git-remotes")]
    public void Remotes_GivesEachWithWhereItPoints() => Answers("git_remotes", null, "origin", "upstream.git");

    [TestMethod]
    [AgentCovers(Viewlet + "git_tags")]
    [CoversNode("git-ai-act-git-tags")]
    public void Tags_NamesEachTag() => Answers("git_tags", null, "v1.0.0");

    [TestMethod]
    [AgentCovers(Viewlet + "git_file_at")]
    [CoversNode("git-ai-act-git-file-at")]
    public void FileAt_GivesTheFileAsItWasThen() => On(async (page, _) =>
    {
        var answer = await page.AnsweredAsync("git_file_at", new JsonObject { ["revision"] = "v1.0.0", ["path"] = "widgets.txt" });

        StringAssert.Contains(answer, "alpha");
        Assert.IsFalse(answer.Contains("gadget"));
    });

    [TestMethod]
    [AgentCovers(Viewlet + "git_merge_base")]
    [CoversNode("git-ai-act-git-merge-base")]
    public void MergeBase_GivesWhereTwoBranchesParted() => On(async (page, folder) =>
    {
        var answer = await page.AnsweredAsync("git_merge_base", new JsonObject { ["a"] = "main", ["b"] = "feature/paint" });

        using var repo = new LibGit2Sharp.Repository(folder);
        StringAssert.Contains(answer, repo.Branches["main"].Tip.Sha[..7]);
    });

    [TestMethod]
    [AgentCovers(Viewlet + "git_contains")]
    [CoversNode("git-ai-act-git-contains")]
    public void Contains_NamesTheBranchesAndTagsThatHaveACommit() =>
        Answers("git_contains", new JsonObject { ["revision"] = "v1.0.0" }, "branch main", "branch feature/paint", "tag    v1.0.0");

    [TestMethod]
    [AgentCovers(Viewlet + "git_blame")]
    [CoversNode("git-ai-act-git-blame")]
    public void Blame_SaysWhoLastChangedEachLine() =>
        Answers("git_blame", new JsonObject { ["path"] = "widgets.txt" }, "Ada Contoso", "gadget");

    [TestMethod]
    [AgentCovers(Viewlet + "git_search_history")]
    [CoversNode("git-ai-act-git-search-history")]
    public void SearchHistory_FindsTheCommitThatChangedTheText() =>
        Answers("git_search_history", new JsonObject { ["pattern"] = "gadget" }, GitFixture.SecondSubject);

    [TestMethod]
    [AgentCovers(Viewlet + "git_recovery")]
    [CoversNode("git-ai-act-git-recovery")]
    public void Recovery_NamesTheStashAndWhereHeadHasBeen() => Answers("git_recovery", null, "stash@{0}", GitFixture.StashMessage, "HEAD reflog");

    [TestMethod]
    [AgentCovers(Viewlet + "git_worktrees")]
    [CoversNode("git-ai-act-git-worktrees")]
    public void Worktrees_NamesEachLinkedOne() => Answers("git_worktrees", null, "held");

    [TestMethod]
    [AgentCovers(Viewlet + "git_compare")]
    [CoversNode("git-ai-act-git-compare")]
    public void Compare_GivesWhatCameBetweenTwoPoints() =>
        Answers("git_compare", new JsonObject { ["from"] = "v1.0.0", ["to"] = "main" }, GitFixture.SecondSubject, "polish.txt");

    [TestMethod]
    [AgentCovers(Viewlet + "git_changelog")]
    [CoversNode("git-ai-act-git-changelog")]
    public void Changelog_NamesTheMergedPullRequests() =>
        Answers("git_changelog", new JsonObject { ["from"] = "v1.0.0" }, "MERGED PULL REQUESTS (1)", "#7  Polish the widgets", "Ada Contoso");

    [TestMethod]
    [AgentCovers(Viewlet + "git_branch_audit")]
    [CoversNode("git-ai-act-git-branch-audit")]
    public void BranchAudit_TellsTheMergedFromTheUnmerged() => On(async (page, _) =>
    {
        var lines = (await page.AnsweredAsync("git_branch_audit")).Split('\n');

        StringAssert.Contains(lines.Single(line => line.Contains("feature/polish")), "safe to delete");
        StringAssert.Contains(lines.Single(line => line.Contains("feature/paint")), "UNMERGED");
    });

    [TestMethod]
    [AgentCovers(Viewlet + "git_find_work")]
    [CoversNode("git-ai-act-git-find-work")]
    public void FindWork_FindsTheBranchTheWorkIsOn() => Answers("git_find_work", new JsonObject { ["query"] = "Paint" }, "feature/paint");

    [TestMethod]
    [AgentCovers(Viewlet + "git_file_history")]
    [CoversNode("git-ai-act-git-file-history")]
    public void FileHistory_FollowsAFileThroughItsMove() =>
        Answers("git_file_history", new JsonObject { ["path"] = "docs/notes.txt" }, GitFixture.SecondSubject, "Add the widget list", "notes.txt");

    [TestMethod]
    [AgentCovers(Viewlet + "git_pull_requests")]
    [CoversNode("git-ai-act-forge-prs")]
    public void PullRequests_OfARemoteThatIsNoForge_AreSaidToBeOnesItCannotAskFor() =>
        Answers("git_pull_requests", null, "is not hosted on a forge Nexaflow can query");

    [TestMethod]
    [AgentCovers(Viewlet + "git_issues")]
    [CoversNode("git-ai-act-forge-issues")]
    public void Issues_OfARemoteThatIsNoForge_AreSaidToBeOnesItCannotAskFor() =>
        Answers("git_issues", null, "is not hosted on a forge Nexaflow can query");
}
