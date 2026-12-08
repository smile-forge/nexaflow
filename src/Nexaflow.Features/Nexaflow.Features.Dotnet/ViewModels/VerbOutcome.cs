namespace Nexaflow.Features.Dotnet.ViewModels;

/// <summary>How the last verb the viewlet ran ended, as its status glyph shows it.</summary>
public enum VerbOutcome
{
    /// <summary>No verb has ended since the target was chosen, one is running, or the last was stopped.</summary>
    None,
    Succeeded,
    Failed,
}
