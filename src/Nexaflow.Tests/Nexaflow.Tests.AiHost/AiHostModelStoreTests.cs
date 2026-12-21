using Nexaflow.AiHost.Client;
using Nexaflow.AiHost.Contracts;
using Nexaflow.AiHost.Provisioning;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.AiHost;

/// <summary>
/// The app's view of the AI host's model store is read the first time something asks what is here: reading it starts the host,
/// so a session whose models all run elsewhere never starts one.
/// </summary>
[TestClass]
[CoversNode("ai-model-assets")]
public class AiHostModelStoreTests
{
    private static readonly ModelAsset Weights = new("models/elsewhere/weights.bin", new Uri("https://example.test/weights.bin"), 4, new string('0', 64));

    private static async IAsyncEnumerable<HostReply> Described()
    {
        await Task.Yield();
        yield return new ModelStoreDescribed(1, new ModelStoreState([], new Dictionary<string, long>(), new Dictionary<string, long>(), null, "", false));
    }

    /// <summary>A host that says its store holds nothing, counting how often it is asked.</summary>
    private sealed class CountingHost : IAiHost
    {
        private int _reads;

        public int Reads => Volatile.Read(ref _reads);

        public IAsyncEnumerable<HostReply> SendAsync(Func<long, HostRequest> create, TimeSpan stallLimit, CancellationToken ct = default)
        {
            Interlocked.Increment(ref _reads);
            return Described();
        }

        public Task<IHostStream> OpenStreamAsync(Func<long, HostRequest> create, TimeSpan stallLimit, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SharedBytes> AllocateAsync(int length, CancellationToken ct = default) => throw new NotSupportedException();
        public AiHostEnvironment Environment { get; set; }
        public HostMemory Memory => throw new NotSupportedException();
        public bool IsRunning => false;
        public string? Unreachable => null;
        public event EventHandler? ReachabilityChanged { add { } remove { } }
        public event EventHandler<IReadOnlyList<string>>? ModelFilesChanged { add { } remove { } }
    }

    [TestMethod]
    public async Task TheStore_IsReadTheFirstTimeSomethingAsksWhatIsHere_AndOnlyThen()
    {
        var host  = new CountingHost();

        var store = new AiHostModelStore(host);
        Assert.AreEqual(0, host.Reads, "making the store asks the host nothing");

        Assert.IsFalse(store.Has(Weights), "nothing is here before the store is read");
        await store.Read.WaitAsync(TimeSpan.FromSeconds(10));
        store.Has(Weights);

        Assert.AreEqual(1, host.Reads, "the first question reads the store, once");
    }
}
