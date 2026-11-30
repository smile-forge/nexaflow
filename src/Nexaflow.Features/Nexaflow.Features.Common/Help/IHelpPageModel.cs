namespace Nexaflow.Features.Common.Help;

/// <summary>
/// The Help page's view-model, as the shell's Help button sees it: the page kind it opens, and whether the reader has moved within help
/// themselves — which keeps the page where they took it rather than following the page they are using.
/// </summary>
public interface IHelpPageModel
{
    /// <summary>The Help page's page kind.</summary>
    const string PageKind = "Help";

    /// <summary>True once the reader has moved within help themselves; the Help button unpins it.</summary>
    bool IsPinned { get; }
}
