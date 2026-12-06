using Nexaflow.Elevation.Contracts;
using Nexaflow.Localization;

namespace Nexaflow.Features.SystemInfo.ViewModels;

/// <summary>A startup type a service can be set to: the invariant value the elevation bridge is given, and its words.</summary>
/// <remarks>Its text is its label, so a picker's item is named by what it shows — to a screen reader and to UI Automation.</remarks>
public sealed record StartModeOption(string Mode, string Label)
{
    /// <summary>The four startup types a service is offered, in the order Windows lists them.</summary>
    public static IReadOnlyList<StartModeOption> Offered { get; } =
    [
        new(ServiceStartModes.Automatic,        Str.Get("SystemInfo.Services.StartMode.Automatic")),
        new(ServiceStartModes.AutomaticDelayed, Str.Get("SystemInfo.Services.StartMode.AutomaticDelayed")),
        new(ServiceStartModes.Manual,           Str.Get("SystemInfo.Services.StartMode.Manual")),
        new(ServiceStartModes.Disabled,         Str.Get("SystemInfo.Services.StartMode.Disabled")),
    ];

    public override string ToString() => Label;
}
