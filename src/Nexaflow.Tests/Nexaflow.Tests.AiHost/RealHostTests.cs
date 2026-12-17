using Nexaflow.AiHost.Client;
using Nexaflow.AiHost.Contracts;
using Nexaflow.Tests.Fixtures;
using Nexaflow.AiHost.Catalog;
using Nexaflow.AiHost.Provisioning;

namespace Nexaflow.Tests.AiHost;

/// <summary>The host executable itself, as the app runs it: started, describing its runtime, and gone when the app
/// lets go of it.</summary>
[TestClass]
[CoversNode("ai-host")]
public class RealHostTests
{
    private string _aiDir = null!;

    [TestInitialize]
    public void Init() => _aiDir = TestTemp.CreateSubdirectory("nexaflow-aihost-").FullName;

    [TestCleanup]
    public void Done()
    {
        try { Directory.Delete(_aiDir, recursive: true); }
        catch (IOException) { /* a log still closing */ }
    }

    private static string HostPath => Path.Combine(AppContext.BaseDirectory, "AiHost", "Nexaflow.AiHost.exe");

    /// <summary>Starts the real host, keeping hold of the process the client watches.</summary>
    private sealed class Recording(IAiHostLauncher inner) : IAiHostLauncher
    {
        public IAiHostProcess? Process { get; private set; }

        public IAiHostProcess Start(string pipeName, string token, AiHostEnvironment environment, IAiHostSystem system)
            => Process = inner.Start(pipeName, token, environment, system);

        public HostMemory Memory => inner.Memory;
    }

    [TestMethod]
    public async Task TheHostDescribesItsRuntime()
    {
        await using var client = new AiHostClient(MachineSystem.Instance, new ProcessAiHostLauncher(HostPath, _aiDir));

        HostDescription? description = null;
        await foreach (var reply in client.SendAsync(id => new DescribeHost(id), TimeSpan.FromSeconds(30)))
            description = reply as HostDescription;

        Assert.IsNotNull(description);
        StringAssert.StartsWith(description.RuntimeVersion, "1.");
        CollectionAssert.Contains(description.ExecutionProviders.ToArray(), "CPUExecutionProvider");
        Assert.IsFalse(Directory.EnumerateFiles(_aiDir, "aihost-*.log", SearchOption.AllDirectories).Any(),
                       "with no log folder named — safety logging off — the host keeps no log");
    }

    [TestMethod]
    public async Task TheHostLogs_InTheFolderTheAppNames()
    {
        var logs = Path.Combine(_aiDir, "safety-logs");
        await using (var client = new AiHostClient(MachineSystem.Instance, new ProcessAiHostLauncher(HostPath, _aiDir, logDirectory: () => logs)))
            await foreach (var _ in client.SendAsync(id => new DescribeHost(id), TimeSpan.FromSeconds(30))) { }

        var kept = Directory.EnumerateFiles(logs, "aihost-*.log").ToList();
        Assert.AreEqual(1, kept.Count, "one file for the host's process, in the folder it was handed");
        using var reader = new StreamReader(new FileStream(kept[0], FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        StringAssert.Contains(reader.ReadToEnd(), "connected", "what the host did is in it");
    }

    [TestMethod]
    public async Task TheHostExits_WhenTheAppLetsGo()
    {
        var launcher = new Recording(new ProcessAiHostLauncher(HostPath, _aiDir));
        var client = new AiHostClient(MachineSystem.Instance, launcher);
        await foreach (var _ in client.SendAsync(id => new DescribeHost(id), TimeSpan.FromSeconds(30))) { }
        var exited = launcher.Process!.Exited;

        await client.DisposeAsync();

        Assert.AreEqual(0, await exited.WaitAsync(TimeSpan.FromSeconds(10)), "closing the pipe ends the host cleanly");
    }

    [TestMethod]
    public async Task AnApp_LearnsWhatIsInTheHostsStore_AndIsRefusedWhatTheHostWillNotFetch()
    {
        await using var client = new AiHostClient(MachineSystem.Instance, new ProcessAiHostLauncher(HostPath, _aiDir, downloads: false));
        var store = new AiHostModelStore(client);
        await store.RefreshAsync();
        var named = HostCatalog.Models.SelectMany(m => m.Files).Where(f => f.Archive is null).MinBy(f => f.Size)!;
        var stray = new ModelAsset("models/elsewhere/weights.bin", new Uri("https://example.test/weights.bin"), 4, new string('0', 64));

        Assert.IsFalse(store.Has(named), "an empty store holds nothing the catalog names");
        Assert.IsFalse(store.HadEarlierRuntimePack);
        var off     = await Assert.ThrowsExactlyAsync<AiHostException>(() => store.EnsureAllAsync([named]));
        var unnamed = await Assert.ThrowsExactlyAsync<AiHostException>(() => store.EnsureAllAsync([stray]));

        Assert.AreEqual(HostErrorKind.Refused, off.Kind, "this run downloads nothing");
        Assert.AreEqual(HostErrorKind.NotFound, unnamed.Kind, "the host fetches only what its catalog names");
        Assert.IsFalse(store.Has(named));
    }

    [TestMethod]
    public async Task AMissingHost_IsUnavailable()
    {
        await using var client = new AiHostClient(MachineSystem.Instance, new ProcessAiHostLauncher(Path.Combine(_aiDir, "absent.exe"), _aiDir));

        var ex = await Assert.ThrowsExactlyAsync<AiHostException>(async () =>
        {
            await foreach (var _ in client.SendAsync(id => new DescribeHost(id), TimeSpan.FromSeconds(30))) { }
        });

        Assert.AreEqual(AiHostFailure.Unavailable, ex.Failure);
    }
}
