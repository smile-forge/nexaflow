using Nexaflow.Features.SystemInfo.Models;
using Nexaflow.Localization;

namespace Nexaflow.Features.SystemInfo.ViewModels;

/// <summary>A scope of environment variables the page shows, and its words.</summary>
/// <remarks>Its text is its label, so a picker's item is named by what it shows — to a screen reader and to UI Automation.</remarks>
public sealed record ScopeOption(EnvScope Scope, string Label)
{
    /// <summary>The two persistent scopes, the user's own first.</summary>
    public static IReadOnlyList<ScopeOption> Offered { get; } =
    [
        new(EnvScope.User,    LabelOf(EnvScope.User)),
        new(EnvScope.Machine, LabelOf(EnvScope.Machine)),
    ];

    /// <summary><paramref name="scope"/> in the user's language.</summary>
    public static string LabelOf(EnvScope scope) => scope switch
    {
        EnvScope.User    => Str.Get("SystemInfo.EnvVars.Scope.User"),
        EnvScope.Machine => Str.Get("SystemInfo.EnvVars.Scope.Machine"),
        _                => scope.ToString(),
    };

    public override string ToString() => Label;
}
