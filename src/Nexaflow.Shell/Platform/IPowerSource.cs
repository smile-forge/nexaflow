namespace Nexaflow.Shell.Platform;

/// <summary>Whether the machine runs on battery now, and when that changes. A machine with no battery never does.</summary>
public interface IPowerSource
{
    bool OnBattery { get; }

    /// <summary>Raised, on any thread, when the machine moves between battery and mains.</summary>
    event EventHandler? Changed;
}
