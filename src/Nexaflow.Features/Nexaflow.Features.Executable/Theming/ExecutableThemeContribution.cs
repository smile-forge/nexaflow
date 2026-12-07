using System;
using System.Collections.Generic;
using Nexaflow.Features.Common;

namespace Nexaflow.Features.Executable.Theming;

/// <summary>
/// Ships the entropy ramp tokens (<c>Executable.Entropy.*</c>). Discovered by reflection and merged below the active theme, so a
/// theme that wants a different ramp just redefines the keys — the shell never needs to know this feature exists.
/// </summary>
public sealed class ExecutableThemeContribution : IThemeContribution
{
    public IReadOnlyList<Uri> ResourceDictionaryUris =>
    [
        new("avares://Nexaflow.Features.Executable/Theming/ExecutableTheme.axaml"),
    ];
}
