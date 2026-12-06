using System;
using System.Collections.Generic;
using Nexaflow.Features.Common;

namespace Nexaflow.Features.WindowsFileSystem.Theming;

/// <summary>
/// Contributes the This PC row tokens (<c>Drive.*</c>) as theme fallbacks. The feature system discovers this by reflection
/// (like <see cref="IPageRegistration"/>) and the app merges the dictionary below the active theme, so the defaults apply
/// everywhere and any theme may retune a <c>Drive.*</c> key by name — no shell⇄feature reference either way.
/// </summary>
public sealed class WindowsFileSystemThemeContribution : IThemeContribution
{
    public IReadOnlyList<Uri> ResourceDictionaryUris =>
    [
        new("avares://Nexaflow.Features.WindowsFileSystem/Theming/WindowsFileSystemTheme.axaml"),
    ];
}
