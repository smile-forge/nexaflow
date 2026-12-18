using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Icons;
using Nexaflow.Localization;

namespace Nexaflow.Features.Font.FileActions;

/// <summary>Opens font file(s) in the Font viewer tab. A multi-selection opens ONE tab comparing all the
/// chosen fonts (not one tab each). Matched to font files via the <c>/font</c> experience (see
/// default-filemap.json).</summary>
public sealed class OpenAsFontAction(IShellServices shell) : IFileAction, ICacheable
{
    public static string? StaticExperienceId => "/font";
    public string ExperienceId => "/font";
    public string ExperienceDescription => Str.Get("Font.Action.Description");

    public string DisplayName => Str.Get("Font.Action.AsFont");
    public IconRef Icon => IconRef.Emoji("🔤");

    public bool IsDestructive => false;
    public bool SupportsMultipleFiles => true;
    public bool RequiresRefresh => false;
    public bool CanPerformAction => true;
    public bool OpensViewer => true;

    public Task<bool> PerformActionAsync(string filePath, CancellationToken ct = default) => Task.FromResult(Open([filePath]));

    public Task<bool> PerformActionAsync(IEnumerable<string> filePaths, CancellationToken ct = default) => Task.FromResult(Open(filePaths));

    /// <inheritdoc/>
    public PageOpening? ViewerPageFor(string filePath) => FontFileTypes.IsFont(filePath) ? new PageOpening(FontTabRegistration.StaticPageKind, new() { ["paths"] = filePath }) : null;

    private bool Open(IEnumerable<string> filePaths)
    {
        var fonts = filePaths.Where(FontFileTypes.IsFont).ToList();
        if (fonts.Count == 0) return false;
        shell.OpenTab(FontTabRegistration.StaticPageKind,
            new Dictionary<string, string> { ["paths"] = string.Join('|', fonts) });
        return true;
    }
}
