namespace Nexaflow.IO.Common.Shell;

/// <summary>The other applications' windows open on the desktop.</summary>
public interface IDesktopWindowList
{
    /// <summary>
    /// The titles of the visible, titled top-level windows, each once and at most <paramref name="cap"/> of them: which other
    /// applications the person has open, as the assistant is told when allowed. Best effort — what it can read.
    /// </summary>
    IReadOnlyList<string> VisibleTitles(int cap);
}
