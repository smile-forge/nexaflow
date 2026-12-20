using Nexaflow.IO.Network.Adapters;
using Nexaflow.IO.Network.Guard;
using Nexaflow.IO.Network.Model;
using Nexaflow.IO.Network.Probes;

namespace Nexaflow.Features.Network.Model;

/// <summary>What one discovery sweep came back with: the devices now known, in the order the page lists them.</summary>
public sealed record DeviceSweep(IReadOnlyList<DeviceNode> Devices, int Observations, IReadOnlyList<string> Log);

/// <summary>
/// Everything known about this machine's segments, and the one way anything the page does reaches the wire.
/// </summary>
/// <remarks>
/// <para>
/// The guard is built from Options → Network and given the adapter list before anything runs, so the set of legal targets
/// is exactly the set of segments this machine is on, less the ones the user excluded. Nothing here can widen that, and
/// neither can a probe or an action: both are handed a transport made here.
/// </para>
/// <para>
/// One graph for the life of the page rather than one per sweep: a device seen last time and missing now is <i>absent</i>
/// rather than forgotten, and a fact an action established has somewhere to live until the next discovery either confirms
/// or supersedes it.
/// </para>
/// </remarks>
public sealed class DeviceDiscovery
{
    private readonly NetworkGuard _guard;
    private readonly Func<NetworkGuard, RunBudget, IGuardedTransport> _wire;
    private readonly DeviceGraph _graph = new();
    private readonly IReadOnlyList<(string AdapterId, string Segment)> _sweptNetworks;

    /// <param name="wire">Makes the transport a run sends through, from the guard that judges every send and the budget the run spends.
    /// Null is the machine's own sockets; whatever is given is still handed the guard, so the kill switch and the limits hold over it.</param>
    public DeviceDiscovery(NetworkConfig config, IReadOnlyList<NetworkAdapterInfo> adapters,
                           Func<NetworkGuard, RunBudget, IGuardedTransport>? wire = null)
    {
        _wire = wire ?? ((guard, budget) => new UdpTransport(guard, budget));
        Adapters = adapters;
        _sweptNetworks = config.SweptNetworks();

        _guard = new NetworkGuard(config.Limits()) { Enabled = config.Enabled };
        _guard.SetAdapters(adapters);
        _guard.SetSweepConsent(_sweptNetworks);
    }

    /// <summary>
    /// Discovery on this machine's usable adapters. An excluded adapter is gone from the page AND from the guard's
    /// allow-list — hidden and not-a-legal-target are one decision, made in Options → Network.
    /// </summary>
    public static DeviceDiscovery OnThisMachine(NetworkConfig config)
        => new(config, [.. NetworkAdapters.Usable().Where(a => !config.IsExcluded(a.Id))]);

    /// <summary>The adapters the page looks through and sends from.</summary>
    public IReadOnlyList<NetworkAdapterInfo> Adapters { get; }

    /// <summary>
    /// A transport through the guard with a budget of its own. Each sweep and each action gets a fresh one: a user gesture
    /// is not part of a sweep's allowance, and must not be refused because a discovery earlier spent it.
    /// </summary>
    public IGuardedTransport NewTransport() => _wire(_guard, new RunBudget());

    /// <summary>Runs <paramref name="probes"/> once over every adapter, into the graph, and lists what is now known.</summary>
    public async Task<DeviceSweep> SweepAsync(IReadOnlyList<INetworkProbe> probes, CancellationToken ct)
    {
        var run = new DiscoveryRun(Adapters, NewTransport(), graph: _graph, sweepNetworks: _sweptNetworks);
        var result = await run.SweepAsync(probes, ct).ConfigureAwait(false);

        var devices = _graph.Nodes
            .Where(IsADevice)
            .OrderByDescending(n => n.IsNew)
            .ThenBy(n => n.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new DeviceSweep(devices, result.Observations, [.. result.Log]);
    }

    /// <summary>
    /// Folds what an action learned into the graph, through the same door a probe's observation goes, so it belongs to the
    /// device and is dated.
    /// </summary>
    public void Learn(ProbeObservation learned) => _graph.Observe(learned);

    /// <summary>
    /// Whether a graph node is something that was <b>found</b>, rather than somewhere a finding pointed.
    /// </summary>
    /// <remarks>
    /// <c>DeviceGraph.ResolveEdge</c> mints a stub for the far end of an edge nothing has described yet — deliberately, so
    /// the topology is not full of holes. A stub has an identity and no facts, and it is not a discovery: the router's IPv6
    /// link-local turned up as one on the first real run. A topology view will want these; a list of what is on the network
    /// does not.
    /// </remarks>
    private static bool IsADevice(DeviceNode node) => node.Facts.Count > 0;
}
