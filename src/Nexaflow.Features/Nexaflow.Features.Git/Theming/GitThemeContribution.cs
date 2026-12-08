using Nexaflow.Features.Common;

namespace Nexaflow.Features.Git.Theming;

/// <summary>
/// Contributes the Git logo strip's colours (<c>Git.Logo*</c>) as theme fallbacks. FeatureManager
/// discovers this by reflection (like <see cref="IPageRegistration"/>) and the shell's theme manager merges the
/// dictionary below the active theme, so the brand orange applies everywhere and any theme may retune a
/// <c>Git.Logo*</c> key by name — no shell⇄feature reference either way.
/// </summary>
public sealed class GitThemeContribution : IThemeContribution
{
    public IReadOnlyList<Uri> ResourceDictionaryUris =>
    [
        new("avares://Nexaflow.Features.Git/Theming/GitTheme.axaml"),
    ];
}
