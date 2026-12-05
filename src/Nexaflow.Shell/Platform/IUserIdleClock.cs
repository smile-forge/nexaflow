namespace Nexaflow.Shell.Platform;

/// <summary>
/// How long since the user last touched the machine — any keyboard or pointer input, in any application. The user typing elsewhere
/// is still here; only a machine left alone is idle.
/// </summary>
public interface IUserIdleClock
{
    /// <summary>The time since the last keyboard or pointer input anywhere on the machine.</summary>
    TimeSpan SinceLastInput { get; }
}
