namespace Nexaflow.Features.Git.Models;

/// <summary>
/// The meaning of one run of the Git bar's status line. The model decides the <em>meaning</em> (this count is a problem, this
/// state is good) and the view gives each tone a theme brush — so the wording and severity are testable without a UI, and no
/// colour is decided outside a view.
/// </summary>
public enum GitTone
{
    /// <summary>Ordinary text — the default foreground.</summary>
    Normal,
    /// <summary>De-emphasised: ahead/behind arrows, "pushed", "no upstream".</summary>
    Muted,
    /// <summary>A good state — clean tree, staged work, merged branch.</summary>
    Good,
    /// <summary>Needs attention but isn't broken — modified files, unmerged, unpushed.</summary>
    Caution,
    /// <summary>An error state — a broken worktree remnant.</summary>
    Bad,
}

/// <summary>One run of the status line: its text and what that text <em>means</em>.</summary>
/// <seealso cref="GitTone"/>
public sealed record GitStatusSegment(string Text, GitTone Tone);
