using Nexaflow.Features.Common.ThisPc;
using Nexaflow.Features.Wsl;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Wsl;

/// <summary>WSL distros in This PC: a row per mounted distro, a Linux on this PC opening at its root, no other location among them,
/// and the rows following the runtime as distros are mounted.</summary>
[TestClass]
[CoversNode("locations-this-pc")]
public sealed class WslThisPcProviderTests
{
    private sealed class Locations : ILocationDirectory
    {
        private readonly Dictionary<string, LocationCondition> _conditions = [];

        public IReadOnlyList<MountedLocation> Mounted { get; set; } = [];

        public IReadOnlyList<UnreachableLocation> Unreachable { get; set; } = [];

        public event Action? Changed;

        public event Action<string>? ConditionChanged;

        public void Change() => Changed?.Invoke();

        public ValueTask<LocationCondition> ConditionAsync(string id, CancellationToken ct)
            => new(_conditions.GetValueOrDefault(id, LocationCondition.Ready));

        public Dictionary<string, LocationSpace> Spaces { get; } = [];

        public List<string> SpacesAsked { get; } = [];

        public ValueTask<LocationSpace?> SpaceAsync(string id, CancellationToken ct)
        {
            SpacesAsked.Add(id);
            return new(Spaces.GetValueOrDefault(id));
        }

        public void Condition(string id, LocationCondition condition)
        {
            _conditions[id] = condition;
            ConditionChanged?.Invoke(id);
        }
    }

    private static MountedLocation Distro(string name)
        => new($"wsl-{name.ToLowerInvariant()}", name, "wsl", $"::wsl-{name.ToLowerInvariant()}",
               LocationCapabilities.Shell | LocationCapabilities.SameMachine, $"wsl://{name}/");

    private static readonly MountedLocation Nas = new("sftp-nas", "NAS", "sftp", "::sftp-nas", LocationCapabilities.Shell, "sftp://nas/");

    [TestMethod]
    public async Task ADistroIsALinuxRow_OpeningAtItsRoot_AndNoOtherLocationIs()
    {
        var provider = new WslThisPcProvider(new Locations { Mounted = [Nas, Distro("Ubuntu")] });

        var row = provider.GetItems().Single();
        Assert.AreEqual("::wsl-ubuntu", row.TargetPath);
        Assert.AreEqual("Ubuntu", row.Label);
        Assert.AreEqual(ThisPcItemIcon.Linux, row.Icon, "a distro is a Linux on this PC, not a disk");
        Assert.AreEqual(ThisPcItemBacking.Virtual, row.Backing, "served by the file system, not mounted from a folder");

        var detail = await provider.GetDetailAsync(row);
        Assert.IsTrue(detail.Available);
        Assert.IsTrue(detail.HasChildren);
    }

    [TestMethod]
    public void TheRowsFollowTheRuntime_InTheOrderItMountedThem()
    {
        var directory = new Locations();
        var provider  = new WslThisPcProvider(directory);
        bool told = false;
        provider.Changed += () => told = true;

        directory.Mounted = [Distro("Debian"), Distro("Alpine")];
        directory.Change();

        Assert.IsTrue(told);
        CollectionAssert.AreEqual(new[] { "Debian", "Alpine" }, provider.GetItems().Select(r => r.Label).ToArray(), "the default distro first");
    }

    [TestMethod]
    public async Task ADistroWslIsNotRunning_IsStoppedButOpens_AndOneNexaflowCouldNotReach_IsOutOfReachSayingWhy()
    {
        var directory = new Locations { Mounted = [Distro("Ubuntu"), Distro("docker-desktop"), Nas] };
        var provider  = new WslThisPcProvider(directory);
        var told      = new List<string>();
        provider.DetailChanged += told.Add;

        directory.Condition("wsl-ubuntu", new LocationCondition(LocationReadiness.Stopped));
        directory.Condition("wsl-docker-desktop", new LocationCondition(LocationReadiness.Failed,
            "The WSL helper in 'docker-desktop' stopped: Error loading shared library libstdc++.so.6"));
        directory.Condition("sftp-nas", new LocationCondition(LocationReadiness.Failed, "no route"));
        var rows = provider.GetItems();

        var stopped = await provider.GetDetailAsync(rows[0]);
        Assert.IsTrue(stopped is { Available: true, Stopped: true, HasChildren: true }, "a stopped distro is there, and opening it starts it");
        Assert.IsNotNull(stopped.Note, "its hover says opening it starts it");

        var failed = await provider.GetDetailAsync(rows[1]);
        Assert.IsFalse(failed.Available);
        StringAssert.Contains(failed.Note!, "libstdc++", "its hover says why Nexaflow could not reach it");

        CollectionAssert.AreEqual(new[] { "wsl-ubuntu", "wsl-docker-desktop" }, told, "each distro whose condition changed is probed again, and no other location");
    }

    [TestMethod]
    public async Task ARunningDistro_SaysItsFileSystemAndHowFullItIs_AndAStoppedOneIsNotAsked()
    {
        var directory = new Locations { Mounted = [Distro("Ubuntu"), Distro("Debian")] };
        directory.Spaces["wsl-ubuntu"] = new LocationSpace("ext4", 1000, 250);
        directory.Condition("wsl-debian", new LocationCondition(LocationReadiness.Stopped));
        var provider = new WslThisPcProvider(directory);
        var rows     = provider.GetItems();

        var running = await provider.GetDetailAsync(rows[0]);
        Assert.AreEqual(("ext4", 750L, 1000L), (running.FileSystem, running.UsedBytes, running.TotalBytes), "a distro's row reads as a volume's");

        var stopped = await provider.GetDetailAsync(rows[1]);
        Assert.AreEqual((null, 0L), (stopped.FileSystem, stopped.TotalBytes));
        CollectionAssert.AreEqual(new[] { "wsl-ubuntu" }, directory.SpacesAsked, "a stopped distro's room is never asked");
    }
}
