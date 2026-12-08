using System;
using System.Collections.Generic;
using Nexaflow.Features.Common;

namespace Nexaflow.Features.Audio.Theming;

/// <summary>
/// Contributes the audio player's own colour tokens (<c>Audio.*</c>) as theme fallbacks. Discovered by reflection (like
/// <see cref="IPageRegistration"/>) and merged below the active theme, so the defaults apply everywhere and any theme may retune an
/// <c>Audio.*</c> key by name — the shell never needs to know this feature exists.
/// </summary>
public sealed class AudioThemeContribution : IThemeContribution
{
    public IReadOnlyList<Uri> ResourceDictionaryUris =>
    [
        new("avares://Nexaflow.Features.Audio/Theming/AudioTheme.axaml"),
    ];
}
