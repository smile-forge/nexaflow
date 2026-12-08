using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Projects.Model;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>One backlog status as the Projects settings edit it: a working copy of a <see cref="BacklogStatusDef"/>,
/// written back only when the settings are saved.</summary>
public sealed partial class BacklogStatusRow : ObservableObject
{
    /// <summary>The status's stable key — never changes once made, so relabelling never moves an item.</summary>
    public string Key { get; }

    [ObservableProperty] private string _label = string.Empty;

    /// <summary>A <c>Swatch.*</c> key: the status's colour from the theme's shared bank.</summary>
    [ObservableProperty] private string _swatchKey = "Swatch.Slate";

    /// <summary>Whether this is the terminal "cancelled" state — skipped by Progress, reached only from the dropdown.</summary>
    [ObservableProperty] private bool _isTerminalCancelled;

    /// <summary>The label is blank, or the same as another status's.</summary>
    [ObservableProperty] private bool _hasLabelError;

    public BacklogStatusRow(BacklogStatusDef status)
    {
        Key                  = status.Key;
        _label               = status.Label;
        _swatchKey           = status.SwatchKey;
        _isTerminalCancelled = status.IsTerminalCancelled;
    }

    public BacklogStatusRow(string key) => Key = key;

    partial void OnSwatchKeyChanged(string value)
    {
        if (string.IsNullOrEmpty(value)) SwatchKey = "Swatch.Slate";
    }

    public BacklogStatusDef ToModel() => new()
    {
        Key                 = Key,
        Label               = (Label ?? string.Empty).Trim(),
        SwatchKey           = SwatchKey,
        IsTerminalCancelled = IsTerminalCancelled,
    };
}
