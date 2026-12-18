using Nexaflow.Features.Common;
using Nexaflow.Features.Writing.Model;
using Nexaflow.Icons;
using Nexaflow.Localization;

namespace Nexaflow.Features.Writing.FileActions;

/// <summary>
/// Opens a text file in a Writing page, as writing: its lines drawn as one page of flowing text, read-only until editing starts. Offered
/// beside the text page rather than in its place, so a text file still opens as text.
/// </summary>
public sealed class AsWritingAction(IShellServices shellServices) : IFileAction, ICacheable
{
    public bool    IsDestructive          => false;
    public bool    SupportsMultipleFiles  => false;
    public IconRef Icon                   => IconRef.Emoji("✍️");
    public string  DisplayName            => Str.Get("Writing.Action.AsWriting");
    public static string? StaticExperienceId => "/text/writing";
    public string  ExperienceId           => "/text/writing";
    public string  ExperienceDescription  => Str.Get("Writing.Action.AsWritingDescription");
    public bool    RequiresRefresh        => false;
    public bool    CanPerformAction       => true;
    public bool    OpensViewer            => true;

    public Task<bool> PerformActionAsync(string filePath, CancellationToken ct = default) => PageOpening.InTab(shellServices, ViewerPageFor(filePath));

    /// <inheritdoc/>
    public PageOpening? ViewerPageFor(string filePath) => new(WritingTabRegistration.StaticPageKind, Opening(filePath));

    public Task<bool> PerformActionAsync(IEnumerable<string> filePaths, CancellationToken ct = default)
    {
        foreach (var path in filePaths)
        {
            shellServices.OpenTab(WritingTabRegistration.StaticPageKind, Opening(path));
            return Task.FromResult(true);
        }
        return Task.FromResult(false);
    }

    /// <summary>What a Writing page is opened with to show <paramref name="path"/> as plain text, whatever its extension.</summary>
    private static Dictionary<string, string> Opening(string path) => new()
    {
        ["path"]                                 = path,
        [WritingTabRegistration.FormatParameter] = PlainWritingFormat.FormatId,
    };
}
