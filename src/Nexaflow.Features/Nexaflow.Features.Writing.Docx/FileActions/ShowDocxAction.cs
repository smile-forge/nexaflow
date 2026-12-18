using Nexaflow.Features.Common;
using Nexaflow.Icons;
using Nexaflow.Localization;

namespace Nexaflow.Features.Writing.Docx.FileActions;

/// <summary>
/// Opens a Word document in a Writing page. The bundled file-type map points <c>/document/docx</c> at <c>*.docx</c> and <c>*.dotx</c> —
/// not a document or template carrying macros, which Nexaflow does not open — so this is what a double-click does. One document per tab — opening several files opens the first.
/// </summary>
public sealed class ShowDocxAction(IShellServices shell) : IFileAction, ICacheable
{
    public static string? StaticExperienceId => "/document/docx";
    public string ExperienceId => "/document/docx";
    public string ExperienceDescription => Str.Get("Docx.Action.AsDocxDescription");

    public string DisplayName => Str.Get("Docx.Action.AsDocx");
    public IconRef Icon => IconRef.Emoji("📘");
    public string? Tooltip => Str.Get("Docx.Action.AsDocxTip");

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

    /// <summary>What a Writing page is opened with to show <paramref name="path"/> as a Word document.</summary>
    internal static Dictionary<string, string> Opening(string path) => new()
    {
        ["path"]   = path,
        ["format"] = DocxWritingFormat.FormatId,
    };
}
