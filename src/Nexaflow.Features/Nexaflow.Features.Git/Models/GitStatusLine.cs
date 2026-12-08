using Nexaflow.Features.Git.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.Git.Models;

/// <summary>
/// What a repository's state reads as on the Git bar's status line: the working tree's counts and how far its branch is from
/// the upstream, then — for a linked worktree — whether its branch is merged and pushed. Each run carries what it means
/// (<see cref="GitTone"/>), never a colour.
/// </summary>
public static class GitStatusLine
{
    /// <summary>The working tree's runs, in reading order: staged, modified and untracked counts, then the ahead/behind
    /// arrows — or the single word "clean" when there is none of them.</summary>
    public static IReadOnlyList<GitStatusSegment> Of(GitStatus status)
    {
        var line = new List<GitStatusSegment>();
        if (status.StagedCount    > 0) line.Add(new(Str.Format("Git.Status.StagedFormat",    status.StagedCount),    GitTone.Good));
        if (status.ModifiedCount  > 0) line.Add(new(Str.Format("Git.Status.ModifiedFormat",  status.ModifiedCount),  GitTone.Caution));
        if (status.UntrackedCount > 0) line.Add(new(Str.Format("Git.Status.UntrackedFormat", status.UntrackedCount), GitTone.Normal));

        if (status.Ahead is > 0 || status.Behind is > 0)
        {
            var arrows = new[] { status.Ahead is > 0 ? $"↑{status.Ahead}" : null, status.Behind is > 0 ? $"↓{status.Behind}" : null };
            line.Add(new(string.Join(" ", arrows.Where(a => a is not null)), GitTone.Muted));
        }

        if (line.Count == 0) line.Add(new(Str.Get("Git.Status.Clean"), GitTone.Good));
        return line;
    }

    /// <summary>A linked worktree's runs, read after the working tree's: whether its branch is merged into the mainline and
    /// whether it is pushed — or, for a remnant whose repository will not open, only that it is broken and how to clean it up.</summary>
    public static IReadOnlyList<GitStatusSegment> OfWorktree(GitWorktreeInfo worktree)
    {
        if (worktree.IsBroken) return [new(Str.Get("Git.Status.BrokenRemnant"), GitTone.Bad)];

        var line = new List<GitStatusSegment>();
        if (worktree.MergeTargetBranch is { } target)
            line.Add(worktree.IsMerged
                ? new(Str.Format("Git.Status.MergedIntoFormat", target), GitTone.Good)
                : new(Str.Format("Git.Status.UnmergedVsFormat", target), GitTone.Caution));

        if (!worktree.HasUpstream)  line.Add(new(Str.Get("Git.Status.NoUpstream"), GitTone.Muted));
        else if (worktree.IsPushed) line.Add(new(Str.Get("Git.Status.Pushed"), GitTone.Muted));
        else                        line.Add(new(worktree.AheadOfRemote > 0
                                                     ? Str.Format("Git.Status.UnpushedAheadFormat", worktree.AheadOfRemote)
                                                     : Str.Get("Git.Status.Unpushed"),
                                                 GitTone.Caution));
        return line;
    }
}
