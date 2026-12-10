namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// Says what a UI journey covers in its suite, by key: <c>viewer:.pdf</c>, <c>page:Processes</c>, <c>shell:ribbon</c>,
/// <c>node:hex-edit-ops</c>, <c>config:HexConfig.BytesPerRow</c>, <c>ai:hex-ai-act</c>. Each suite's ledger
/// (<see cref="JourneySuiteLedger"/>) holds what it covers against the keys its sources name — a key no journey covers stays on
/// the suite's <c>still-to-cover.txt</c> until one does. Read from the journeys' source, since nothing references them.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
public sealed class JourneyCoversAttribute(string key) : Attribute
{
    /// <summary>The item covered, as <c>kind:name</c>.</summary>
    public string Key { get; } = key;
}
