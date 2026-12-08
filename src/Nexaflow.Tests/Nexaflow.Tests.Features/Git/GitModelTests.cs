using Nexaflow.Features.Git.Models;
using Nexaflow.Features.Git.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Git;

/// <summary>
/// What a repository's state says in words, with no view-model or UI in the way: the status line's runs and what each means,
/// the tip commit's line and age, a worktree's explanation and the question removing it asks, and the token a refused pull
/// asks for.
/// </summary>
[TestClass]
public class GitModelTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    private static GitStatus Status(int staged = 0, int modified = 0, int untracked = 0, int? ahead = null, int? behind = null,
                                    string? hash = null, string? subject = null, DateTimeOffset? when = null) =>
        new("main", null, ahead, behind,
            [.. Enumerable.Range(0, staged).Select(i => new GitFileChange($"s{i}", "M"))],
            [.. Enumerable.Range(0, modified).Select(i => new GitFileChange($"m{i}", "M"))],
            [.. Enumerable.Range(0, untracked).Select(i => $"u{i}")],
            hash, subject, when, ["main"]);

    private static GitWorktreeInfo Worktree(
        bool merged = true, bool hasUpstream = true, bool pushed = true, int aheadOfRemote = 0,
        int staged = 0, int modified = 0, bool broken = false, bool detached = false, string? mergeTarget = "main") =>
        new("feature-x", "feature-x", "feature/x", detached, hasUpstream ? "origin/feature/x" : null,
            hasUpstream, aheadOfRemote, pushed, mergeTarget, merged, staged, modified, broken);

    // ── Status Line (git-status-line) ─────────────────────────────────────────

    [TestMethod]
    [CoversNode("git-status-line")]
    public void StatusLine_ReadsInOrder_CountsThenArrows_OrCleanWhenThereIsNothing()
    {
        CollectionAssert.AreEqual(new[] { "clean" }, GitStatusLine.Of(Status()).Select(s => s.Text).ToArray());
        CollectionAssert.AreEqual(
            new[] { "1 staged", "2 modified", "3 untracked", "↑4" },
            GitStatusLine.Of(Status(staged: 1, modified: 2, untracked: 3, ahead: 4, behind: 0)).Select(s => s.Text).ToArray());
        CollectionAssert.AreEqual(new[] { "↓2" }, GitStatusLine.Of(Status(behind: 2)).Select(s => s.Text).ToArray(),
            "only behind: the arrows stand alone, and a tree with no changes but arrows is not called clean");
    }

    [TestMethod]
    [CoversNode("git-status-line")]
    public void StatusLine_ForAWorktree_NamesItsMergeTargetOnlyWhenOneIsKnown()
    {
        var unknownTarget = GitStatusLine.OfWorktree(Worktree(mergeTarget: null, pushed: true)).Select(s => s.Text).ToArray();
        CollectionAssert.AreEqual(new[] { "pushed" }, unknownTarget);

        var unpushed = GitStatusLine.OfWorktree(Worktree(pushed: false, aheadOfRemote: 0)).Single(s => s.Tone == GitTone.Caution);
        Assert.AreEqual("unpushed", unpushed.Text, "ahead by nothing it knows of: no count to show");

        var noUpstream = GitStatusLine.OfWorktree(Worktree(hasUpstream: false)).Last();
        Assert.AreEqual(new GitStatusSegment("no upstream", GitTone.Muted), noUpstream);
    }

    [TestMethod]
    [CoversNode("git-status-line")]
    public void StatusLine_ForABrokenRemnant_IsOnlyTheWarning()
        => CollectionAssert.AreEqual(new[] { GitTone.Bad }, GitStatusLine.OfWorktree(Worktree(broken: true)).Select(s => s.Tone).ToArray());

    // ── Last Commit Line (git-last-commit) ────────────────────────────────────

    [TestMethod]
    [CoversNode("git-last-commit")]
    public void CommitAge_StepsThroughEachUnit()
    {
        Assert.AreEqual("just now", GitCommitWords.Age(Now.AddSeconds(-5), Now));
        Assert.AreEqual("5m ago",   GitCommitWords.Age(Now.AddMinutes(-5), Now));
        Assert.AreEqual("2h ago",   GitCommitWords.Age(Now.AddHours(-2), Now));
        Assert.AreEqual("3d ago",   GitCommitWords.Age(Now.AddDays(-3), Now));
        Assert.AreEqual("2mo ago",  GitCommitWords.Age(Now.AddDays(-70), Now));
        Assert.AreEqual("2y ago",   GitCommitWords.Age(Now.AddDays(-800), Now));
    }

    [TestMethod]
    [CoversNode("git-last-commit")]
    public void LastCommitLine_JoinsHashSubjectAndAge_DropsAnEmptySubject_AndIsEmptyWithNoCommit()
    {
        Assert.AreEqual("abc1234  Fix it  ·  3h ago",
            GitCommitWords.LastCommitLine(Status(hash: "abc1234", subject: "  Fix it \n", when: Now.AddHours(-3)), Now));
        Assert.AreEqual("abc1234  3h ago",
            GitCommitWords.LastCommitLine(Status(hash: "abc1234", subject: " ", when: Now.AddHours(-3)), Now));
        Assert.AreEqual(string.Empty, GitCommitWords.LastCommitLine(Status(), Now));
    }

    // ── Worktree badge and removal (git-worktree-badge / git-worktree-remove) ─

    [TestMethod]
    [CoversNode("git-worktree-badge")]
    public void WorktreeTooltip_SaysWhereTheBranchStands()
    {
        var tip = GitWorktreeWords.Tooltip(Worktree(merged: false, pushed: false, aheadOfRemote: 2, modified: 1));

        StringAssert.StartsWith(tip, "Linked git worktree");
        StringAssert.Contains(tip, "Branch: feature/x");
        StringAssert.Contains(tip, "Not merged into main");
        StringAssert.Contains(tip, "2 commit(s) not on origin/feature/x");
        StringAssert.Contains(tip, "1 uncommitted change(s)");
        StringAssert.Contains(GitWorktreeWords.Tooltip(Worktree(mergeTarget: null)), "Merge target unknown");
        StringAssert.Contains(GitWorktreeWords.Tooltip(Worktree(detached: true)), "Branch: (detached)");
    }

    [TestMethod]
    [CoversNode("git-worktree-remove")]
    public void RemovalPrompt_SpellsOutEverythingThatWouldBeLost()
    {
        var prompt = GitWorktreeWords.RemovalPrompt(
            Worktree(merged: false, hasUpstream: true, pushed: false, aheadOfRemote: 2, staged: 1, modified: 3));

        StringAssert.Contains(prompt, "not merged into main");
        StringAssert.Contains(prompt, "2 commit(s) are not on the remote");
        StringAssert.Contains(prompt, "4 uncommitted change(s)");
        StringAssert.Contains(prompt, "the branch 'feature/x'");
    }

    [TestMethod]
    [CoversNode("git-worktree-remove")]
    public void RemovalPrompt_NeverPushed_AndDetached_AreCalledOutDistinctly()
    {
        var neverPushed = GitWorktreeWords.RemovalPrompt(Worktree(merged: false, hasUpstream: false));
        StringAssert.Contains(neverPushed, "never been pushed");

        var detached = GitWorktreeWords.RemovalPrompt(Worktree(detached: true));
        StringAssert.Contains(detached, "This deletes the folder.");
        Assert.IsFalse(detached.Contains("and the branch"), "there is no branch to delete when detached");
    }

    [TestMethod]
    [CoversNode("git-worktree-remove")]
    public void RemovalPrompt_ForABrokenRemnant_ExplainsTheDanglingLink()
    {
        var prompt = GitWorktreeWords.RemovalPrompt(Worktree(broken: true));
        StringAssert.Contains(prompt, "dangling");
        StringAssert.Contains(prompt, "leftover folder");
    }

    [TestMethod]
    [CoversNode("git-worktree-remove")]
    public void AMergedCleanWorktree_RemovesWithoutConfirmation()
    {
        Assert.IsTrue(Worktree(merged: true, staged: 0, modified: 0).CanRemoveWithoutConfirmation);
        Assert.IsFalse(Worktree(merged: false).CanRemoveWithoutConfirmation);
        Assert.IsFalse(Worktree(merged: true, modified: 1).CanRemoveWithoutConfirmation);
        Assert.IsFalse(Worktree(broken: true).CanRemoveWithoutConfirmation);
    }

    // ── The token a refused pull asks for (git-credentials) ──────────────────

    [TestMethod]
    [CoversNode("git-credentials")]
    public void TokenRequest_IsForOrigin_ElseTheFirstRemote_NamedByItsHost()
    {
        var request = GitTokenRequest.For([new("upstream", "https://example.org/u.git"), new("origin", "https://bitbucket.org/team/repo.git")]);
        Assert.AreEqual(new GitTokenRequest("https://bitbucket.org/team/repo.git", "bitbucket.org"), request);

        Assert.AreEqual("example.org", GitTokenRequest.For([new("upstream", "https://example.org/u.git")])!.Host);
        Assert.AreEqual("git@host:team/repo.git", GitTokenRequest.For([new("origin", "git@host:team/repo.git")])!.Host,
            "an scp-style remote is no URI, so it is named as written");
    }

    [TestMethod]
    [CoversNode("git-credentials")]
    public void TokenRequest_HasNothingToAsk_WithoutARemote()
    {
        Assert.IsNull(GitTokenRequest.For([]));
        Assert.IsNull(GitTokenRequest.For([new("origin", " ")]));
    }

    [TestMethod]
    [CoversNode("git-credentials")]
    public void TokenRequest_StoresTheTokenTrimmed_AsTheTokenUser()
        => Assert.AreEqual(new GitCredential("x-token-auth", "abc123"),
                           new GitTokenRequest("https://bitbucket.org/r.git", "bitbucket.org").CredentialFor("  abc123\n"));
}
