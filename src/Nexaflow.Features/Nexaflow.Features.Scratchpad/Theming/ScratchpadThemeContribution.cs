using Nexaflow.Features.Common;

namespace Nexaflow.Features.Scratchpad.Theming;

/// <summary>
/// Contributes the post-it note colour bank (<c>PostIt.*</c>) and the board's own tokens (<c>Scratchpad.*</c>) as theme fallbacks.
/// Discovered by reflection (like <see cref="IPageRegistration"/>) and merged below the active theme, so the pastel defaults apply
/// everywhere and any theme may retune a key by name — no shell⇄feature reference either way.
/// </summary>
public sealed class ScratchpadThemeContribution : IThemeContribution
{
    public IReadOnlyList<Uri> ResourceDictionaryUris =>
    [
        new("avares://Nexaflow.Features.Scratchpad/Theming/ScratchpadTheme.axaml"),
    ];
}
