namespace Nexaflow.Elevation.Contracts;

/// <summary>
/// Runs an <see cref="ElevatedRequest"/> with the administrator's rights, asked for as the OS asks for them: on Windows a UAC prompt
/// and the privilege bridge. The session holds one only where the OS has such a way; without one it answers
/// <see cref="ElevatedErrorKind.Unavailable"/>.
/// </summary>
public interface IElevatedRunner
{
    /// <summary>Runs <paramref name="request"/> elevated. A refusal, a declined prompt or a failure comes back as the result, never thrown.</summary>
    Task<ElevatedResult> RunAsync(ElevatedRequest request, CancellationToken ct = default);
}
