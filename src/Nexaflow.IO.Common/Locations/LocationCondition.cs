namespace Nexaflow.IO.Common.Locations;

/// <summary>Whether a mounted location can be gone into now, as a page shows it before anyone has.</summary>
public enum LocationReadiness
{
    /// <summary>It is there, or nothing says otherwise.</summary>
    Ready,

    /// <summary>It is there but not running — a WSL distro WSL has not started; going into it starts it.</summary>
    Stopped,

    /// <summary>The last connect to it failed and none has succeeded since; <see cref="LocationCondition.Reason"/> says why.</summary>
    Failed,
}

/// <summary>What a mounted location is doing now (<see cref="ILocationDirectory.ConditionAsync"/>).</summary>
/// <param name="Reason">Why it failed, in its backend's words; null unless <see cref="LocationReadiness.Failed"/>.</param>
public sealed record LocationCondition(LocationReadiness Readiness, string? Reason = null)
{
    public static LocationCondition Ready { get; } = new(LocationReadiness.Ready);
}

/// <summary>
/// What one mounted location is doing — running, stopped, failing to connect — read without starting it, and word when that may have
/// changed. The session pool's entry for a connection is its source (<see cref="LocationMount.Condition"/>).
/// </summary>
public interface ILocationConditionSource
{
    /// <summary>The location's condition now. Asked off the UI thread; it never connects.</summary>
    ValueTask<LocationCondition> GetConditionAsync(CancellationToken ct);

    /// <summary>Raised when the condition may have changed — a connect succeeded or failed, a session closed. May fire on any thread.</summary>
    event Action? ConditionChanged;
}
