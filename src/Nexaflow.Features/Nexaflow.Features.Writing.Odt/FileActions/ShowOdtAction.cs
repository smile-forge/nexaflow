using Nexaflow.Features.Common;
using Nexaflow.Icons;
using Nexaflow.Localization;

namespace Nexaflow.Features.Writing.Odt.FileActions;

/// <summary>
/// Opens an OpenDocument text in a Writing page. The bundled file-type map points <c>/document/odt</c> at <c>*.odt</c>, <c>*.ott</c> and
/// <c>*.fodt</c>, so this is what a double-click does. One document per tab — opening several files opens the first.
/// </summary>
public sealed class ShowOdtAction(IShellServices shell) : IFileAction, ICacheable
{
    public static string? StaticExperienceId => "/document/odt";
    public string ExperienceId => "/document/odt";
    public string ExperienceDescription => Str.Get("Odt.Action.AsOdtDescription");

    public string DisplayName => Str.Get("Odt.Action.AsOdt");
    public IconRef Icon => IconRef.Emoji("📄");
    public string? Tooltip => Str.Get("Odt.Action.AsOdtTip");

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

    /// <summary>What a Writing page is opened with to show <paramref name="path"/> as an OpenDocument.</summary>
    internal static Dictionary<string, string> Opening(string path) => new()
    {
        ["path"]   = path,
        ["format"] = OdtWritingFormat.FormatId,
    };
}
