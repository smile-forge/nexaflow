using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.CompilerServices;

using Nexaflow.Features.Network;
using Nexaflow.Features.Network.Model;
using Nexaflow.IO.Network.Adapters;
using Nexaflow.IO.Network.Guard;
using Nexaflow.IO.Network.Model;
using Nexaflow.IO.Network.Probes;
using Nexaflow.Plugins;

namespace Nexaflow.Tests.Agent;

// A network the page can look at and nothing is sent on: one adapter on the documentation range, one layer, and a wire that records.

/// <summary>
/// The wire a discovery sends through in a test. Every send is put to the real guard and booked against the run's budget first — so the
/// kill switch and the packet limit hold here as they do on the sockets — and what it allows is kept, not sent.
/// </summary>
internal sealed class RecordingWire(NetworkGuard guard, RunBudget budget, List<SendIntent> sent) : IGuardedTransport
{
    public Task<GuardDecision> SendUdpAsync(SendIntent intent, ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var decision = budget.Admit(guard, intent);
        if (decision.Allowed) lock (sent) sent.Add(intent);
        return Task.FromResult(decision);
    }

    public IAsyncEnumerable<ReceivedDatagram> SendAndCollectAsync(SendIntent intent, ReadOnlyMemory<byte> payload, TimeSpan window, CancellationToken ct) =>
        throw new AssertFailedException("This wire answers nothing: no test layer collects.");

    public IAsyncEnumerable<ReceivedDatagram> ListenMulticastAsync(IPAddress group, int port, string adapterId, CancellationToken ct) =>
        throw new AssertFailedException("This wire answers nothing: no test layer listens.");

    public Task<IProtocolStream?> ConnectAsync(SendIntent intent, TimeSpan timeout, CancellationToken ct, Action<GuardDecision>? decision = null) =>
        throw new AssertFailedException("This wire opens no streams.");

    public Task<FetchedDocument> FetchAsync(SendIntent intent, Uri url, TimeSpan timeout, CancellationToken ct) =>
        throw new AssertFailedException("This wire fetches nothing.");

    public Task<PingOutcome> PingAsync(SendIntent intent, TimeSpan timeout, CancellationToken ct) =>
        throw new AssertFailedException("This wire pings nothing.");

    public Task<bool> TcpConnectAsync(IPAddress target, int port, TimeSpan timeout, CancellationToken ct) =>
        throw new AssertFailedException("This wire connects to nothing.");
}

/// <summary>A made-up network: the adapter a page looks through, the layer it runs, and what was put on the wire.</summary>
internal sealed class FakeNetwork(int packetsPerSweep = 1)
{
    /// <summary>Every datagram the guard allowed, in the order it was sent.</summary>
    public List<SendIntent> Sent { get; } = [];

    /// <summary>The one adapter, on 192.0.2.0/24 — the range kept for documentation, which no real network uses.</summary>
    public NetworkAdapterInfo Adapter { get; } = Documentation();

    public IReadOnlyList<ISubfeatureHandle<INetworkProbe>> Layers => [new FakeLayer(new FakeProbe(packetsPerSweep))];

    /// <summary>Discovery over the made-up adapter and the recording wire, held to <paramref name="config"/> as the page's own is.</summary>
    public DeviceDiscovery Discovery(NetworkConfig config) =>
        new(config, [Adapter], (guard, budget) => new RecordingWire(guard, budget, Sent));

    private static NetworkAdapterInfo Documentation()
    {
        var adapter = new NetworkAdapterInfo
        {
            Id = "test-eth0", Name = "Contoso Ethernet", Description = "Test adapter",
            Type = NetworkInterfaceType.Ethernet, Status = OperationalStatus.Up, MacAddress = "00:00:5e:00:53:50",
        };
        adapter.Addresses.Add(new AdapterAddress(IPAddress.Parse("192.0.2.50"), 24));
        return adapter;
    }

    /// <summary>The layer: asks <c>packets</c> devices, one datagram each, and reports the first as found.</summary>
    private sealed class FakeProbe(int packets) : INetworkProbe
    {
        private IProbeHost? _host;

        public string ProbeId => "test.layer";
        public string DisplayName => "Test layer";
        public ProbeCost Cost => ProbeCost.Light;
        public IReadOnlyList<ProbeSetting> Settings => [];
        public void Attach(IProbeHost host) => _host = host;
        public bool AppliesTo(NetworkAdapterInfo adapter) => true;

        public async IAsyncEnumerable<ProbeObservation> DiscoverAsync(NetworkAdapterInfo adapter, [EnumeratorCancellation] CancellationToken ct)
        {
            var answered = false;
            for (var i = 0; i < packets; i++)
            {
                var target = IPAddress.Parse($"192.0.2.{100 + i}");
                var decision = await _host!.Transport.SendUdpAsync(new SendIntent
                {
                    Target = target, Port = 9, Layer = SendLayer.Udp, ByteCount = 4,
                    Initiator = SendInitiator.Probe, SourceId = ProbeId, Via = adapter.Addresses[0].Address,
                }, new byte[4], ct);

                if (!decision.Allowed || answered) continue;
                answered = true;

                var now = DateTimeOffset.UtcNow;
                var seen = new ProbeObservation { SourceProbe = ProbeId, ObservedUtc = now };
                seen.Identities.Add(new IdentityClaim(IdentityKind.Ip, target.ToString(), adapter.SegmentId, Confidence.Asserted));
                seen.Facts.Add(new DeviceFact
                {
                    Key = new FactKey("net", "ipv4"), Value = FactValue.OfAddress(target.ToString()),
                    SourceProbe = ProbeId, ObservedUtc = now, Confidence = Confidence.Asserted,
                });
                yield return seen;
            }
        }
    }

    private sealed class FakeLayer(INetworkProbe probe) : ISubfeatureHandle<INetworkProbe>
    {
        public string Owner => "test";
        public string Id => probe.ProbeId;
        public string DisplayName => probe.DisplayName;
        public string Description => "A layer that asks the made-up network.";
        public int Order => 0;
        public bool DefaultEnabled => true;
        public string AssemblyFile => "";
        public bool IsLoaded => true;
        public INetworkProbe Value => probe;
    }
}
