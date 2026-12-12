namespace Nexaflow.IO.Common;

/// <summary>
/// Where what this process keeps on this machine alone goes: <c>%LocalAppData%\Smile\nexaflow</c>, or <c>local</c> under the root a
/// run is set apart in (<see cref="IsolatedRootVariable"/>) — a UI test's, a test host's, a portable install's — so what such a run
/// writes there stays with the rest of its own.
/// </summary>
public static class LocalDataLocation
{
    /// <summary>The variable that sets a run's folders apart, naming the root they are in.</summary>
    public const string IsolatedRootVariable = "NEXAFLOW_CONFIG_DIR";

    /// <summary>This process's folder.</summary>
    public static string Root => For(Environment.GetEnvironmentVariable(IsolatedRootVariable));

    /// <summary>The folder of a run set apart in <paramref name="isolatedRoot"/>; the user's own where none is named.</summary>
    public static string For(string? isolatedRoot) => string.IsNullOrWhiteSpace(isolatedRoot)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Smile", "nexaflow")
        : Path.Combine(isolatedRoot, "local");
}
