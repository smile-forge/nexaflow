using Nexaflow.Features.Common;
using Nexaflow.Icons;
using Nexaflow.Localization;

namespace Nexaflow.Features.Writing.Rtf.FileActions;

/// <summary>
/// Opens a rich-text document in a Writing page, as RTF. The bundled file-type map points <c>/document/rtf</c> at <c>*.rtf</c>, so this is
/// what a double-click does. One document per tab — opening several files opens the first.
/// </summary>
public sealed class ShowRtfAction(IShellServices shell) : IFileAction, ICacheable
{
    public static string? StaticExperienceId => "/document/rtf";
    public string ExperienceId => "/document/rtf";
    public string ExperienceDescription => Str.Get("Rtf.Action.AsRtfDescription");

    public string DisplayName => Str.Get("Rtf.Action.AsRtf");
    public IconRef Icon => IconRef.Emoji("📝");
    public string? Tooltip => Str.Get("Rtf.Action.AsRtfTip");

    public bool IsDestructive => false;
    public bool SupportsMultipleFiles => false;
    public bool CanPerformAction => true;
    public bool RequiresRefresh => false;

    /// <summary>Opens an internal viewer tab, so the "Define New" wizard lists it as a viewer target.</summary>
    public bool OpensViewer => true;

    public Task<bool> PerformActionAsync(string filePath, CancellationToken ct = default) => PageOpening.InTab(shell, ViewerPageFor(filePath));

    /// <inheritdoc/>
    public PageOpening? ViewerPageFor(string filePath) => new("Writing", Opening(filePath));

    public Task<bool> PerformActionAsync(IEnumerable<string> filePaths, CancellationToken ct = default) =>
        filePaths.FirstOrDefault() is { } path ? PerformActionAsync(path, ct) : Task.FromResult(false);

    /// <summary>What a Writing page is opened with to show <paramref name="path"/> as rich text.</summary>
    internal static Dictionary<string, string> Opening(string path) => new()
    {
        ["path"]   = path,
        ["format"] = RtfWritingFormat.FormatId,
    };
}
