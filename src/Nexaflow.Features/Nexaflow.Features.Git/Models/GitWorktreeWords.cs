using System.Text;
using Nexaflow.Features.Git.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.Git.Models;

/// <summary>
/// What a linked worktree's state says to the person about to keep or remove it: the badge's explanation of where its branch
/// stands, and the question removal asks when something would be lost — spelling out exactly what.
/// </summary>
public static class GitWorktreeWords
{
    /// <summary>The worktree badge's explanation: its branch, whether that is merged into the mainline and pushed, and any
    /// uncommitted work — or, for a remnant, that its link is dangling and Remove cleans it up.</summary>
    public static string Tooltip(GitWorktreeInfo worktree)
    {
        if (worktree.IsBroken) return Str.Get("Git.Worktree.Tip.Broken");

        var sb = new StringBuilder(Str.Get("Git.Worktree.Tip.Linked")).Append('\n');
        sb.Append(Str.Format("Git.Worktree.Tip.BranchFormat", BranchLabel(worktree))).Append('\n');
        sb.Append(worktree.MergeTargetBranch is { } t
            ? (worktree.IsMerged ? Str.Format("Git.Worktree.Tip.MergedIntoFormat", t)
                                 : Str.Format("Git.Worktree.Tip.NotMergedIntoFormat", t))
            : Str.Get("Git.Worktree.Tip.MergeTargetUnknown")).Append('\n');
        sb.Append(!worktree.HasUpstream ? Str.Get("Git.Worktree.Tip.NoUpstream")
            : worktree.IsPushed ? Str.Format("Git.Worktree.Tip.PushedToFormat", worktree.Upstream)
            : Str.Format("Git.Worktree.Tip.CommitsNotOnFormat", worktree.AheadOfRemote, worktree.Upstream));
        if (worktree.HasUncommittedChanges)
            sb.Append('\n').Append(Str.Format("Git.Worktree.Tip.UncommittedFormat", worktree.StagedCount + worktree.ModifiedCount));
        return sb.ToString();
    }

    /// <summary>The confirmation asked before removing an unmerged, dirty or broken worktree: what is not merged, what was
    /// never pushed, what is uncommitted, and what removal deletes.</summary>
    public static string RemovalPrompt(GitWorktreeInfo worktree)
    {
        if (worktree.IsBroken)
            return Str.Format("Git.Worktree.Remove.BrokenPromptFormat", worktree.DisplayName);

        var branch = BranchLabel(worktree);
        var sb = new StringBuilder(Str.Format("Git.Worktree.Remove.PromptFormat", worktree.DisplayName)).Append("\n\n");

        if (!worktree.IsMerged)
            sb.Append(worktree.MergeTargetBranch is { } t
                ? Str.Format("Git.Worktree.Remove.NotMergedFormat", branch, t)
                : Str.Format("Git.Worktree.Remove.NoMergeTargetFormat", branch)).Append('\n');

        if (!worktree.HasUpstream)
            sb.Append(Str.Get("Git.Worktree.Remove.NeverPushed")).Append('\n');
        else if (!worktree.IsPushed)
            sb.Append(Str.Format("Git.Worktree.Remove.CommitsLostFormat", worktree.AheadOfRemote)).Append('\n');

        if (worktree.HasUncommittedChanges)
            sb.Append(Str.Format("Git.Worktree.Remove.ChangesLostFormat", worktree.StagedCount + worktree.ModifiedCount)).Append('\n');

        sb.Append('\n').Append(worktree.IsDetached
            ? Str.Get("Git.Worktree.Remove.DeletesFolder")
            : Str.Format("Git.Worktree.Remove.DeletesFolderAndBranchFormat", branch));
        return sb.ToString();
    }

    /// <summary>The worktree's branch as a person reads it. <see cref="GitWorktreeInfo.Branch"/> carries git's invariant
    /// markers for a detached or unreadable worktree; the flags beside it decide which words to show.</summary>
    public static string BranchLabel(GitWorktreeInfo worktree) =>
        worktree.IsBroken     ? Str.Get("Git.Worktree.UnknownBranch")
        : worktree.IsDetached ? Str.Get("Git.Worktree.DetachedBranch")
        : worktree.Branch;
}
