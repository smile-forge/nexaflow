using Nexaflow.Features.Common;
using Nexaflow.Icons;
using Nexaflow.Localization;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Nexaflow.Features.Writing.Markdown.FileActions;

/// <summary>
/// Opens a Markdown document — a .md or .markdown file, or a Markdown Package — in a Writing page, as Markdown.
/// </summary>
public class ShowMarkdownAction : IFileAction, ICacheable
{
    private readonly IShellServices _shellServices;

    public ShowMarkdownAction(IShellServices shellServices) => _shellServices = shellServices;

    public bool   IsDestructive          => false;
    public bool   SupportsMultipleFiles  => false;
    public IconRef Icon                  => IconRef.Emoji("📝");
    public string DisplayName            => "Markdown";
    public static string? StaticExperienceId => "/text/markdown";
    public string ExperienceId           => "/text/markdown";
    public string ExperienceDescription  => Str.Get("Markdown.Action.EditorDescription");
    public bool   RequiresRefresh        => false;
    public bool   CanPerformAction       => true;
    public bool   OpensViewer            => true;

    public Task<bool> PerformActionAsync(string filePath, CancellationToken ct = default) => PageOpening.InTab(_shellServices, ViewerPageFor(filePath));

    /// <inheritdoc/>
    public PageOpening? ViewerPageFor(string filePath) => new("Writing", Opening(filePath));

    public Task<bool> PerformActionAsync(IEnumerable<string> filePaths, CancellationToken ct = default)
    {
        foreach (var path in filePaths)
        {
            _shellServices.OpenTab("Writing", Opening(path));
            return Task.FromResult(true);
        }
        return Task.FromResult(false);
    }

    /// <summary>What a Writing page is opened with to show <paramref name="path"/> as Markdown.</summary>
    internal static Dictionary<string, string> Opening(string path) => new()
    {
        ["path"]   = path,
        ["format"] = MarkdownWritingFormat.FormatId,
    };
}
