using Nexaflow.Localization;

namespace Nexaflow.Features.Processes.Models;

/// <summary>
/// A Windows priority class a process can be set to: its invariant <see cref="System.Diagnostics.ProcessPriorityClass"/> name,
/// which the elevation bridge is given, and its label in the user's language.
/// </summary>
public sealed record PriorityChoice(string Value, string Label)
{
    /// <summary>Every class, lowest first.</summary>
    public static IReadOnlyList<string> Names { get; } = ["Idle", "BelowNormal", "Normal", "AboveNormal", "High", "RealTime"];

    /// <summary>Every class as a choice, lowest first, labelled in the active language.</summary>
    public static IReadOnlyList<PriorityChoice> All() => [.. Names.Select(name => new PriorityChoice(name, LabelOf(name)))];

    public static string LabelOf(string name) => name switch
    {
        "Idle"        => Str.Get("Processes.Priority.Idle"),
        "BelowNormal" => Str.Get("Processes.Priority.BelowNormal"),
        "Normal"      => Str.Get("Processes.Priority.Normal"),
        "AboveNormal" => Str.Get("Processes.Priority.AboveNormal"),
        "High"        => Str.Get("Processes.Priority.High"),
        "RealTime"    => Str.Get("Processes.Priority.RealTime"),
        _             => name,
    };
}
