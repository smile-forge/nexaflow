using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Processes.Models;
using Nexaflow.Features.SystemInfo.Models;
using Nexaflow.Features.SystemInfo.Services;
using Nexaflow.Features.WindowsApps.Models;
using Nexaflow.Features.WindowsApps.Services;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.IO.Usb.Naming;
using Nexaflow.Features.Processes.Services;
using Nexaflow.Tests.Features.Processes;

namespace Nexaflow.Tests.Agent;

// The machine the system pages read here: made up, the same on every computer, and changed only in memory.

internal static class SampleProcesses
{
    /// <summary>Ids no process of any machine has: Windows hands out multiples of four.</summary>
    public const int Shell = 1_000_000_001, Worker = 1_000_000_002, Indexer = 1_000_000_003;

    public static ProcessSample Sample(int pid, string name, double cpu, long memory, int parent = 0, string company = "Contoso") =>
        FakeProcessSource.Sample(pid, name, cpu, memory, memory, parent) with { Company = company };

    /// <summary>A shell that started a worker, and an indexer of its own: the worker the busiest, the indexer the biggest.</summary>
    public static FakeProcessSource Running(params ProcessSample[] also) => new()
    {
        Next = new ProcessSnapshot
        {
            Processes =
            [
                Sample(Shell, "contoso-shell.exe", 1, 20_000_000),
                Sample(Worker, "contoso-worker.exe", 40, 50_000_000, parent: Shell),
                Sample(Indexer, "fabrikam-indexer.exe", 3, 900_000_000, company: "Fabrikam"),
                .. also,
            ],
            SystemCpuPercent = 44,
            MemoryLoadPercent = 61,
            ProcessorCount = 4,
        },
        DetailFunc = pid => pid == Worker ? WorkerDetail() : null,
    };

    public static ProcessDetail WorkerDetail() => new()
    {
        Pid = Worker,
        Name = "contoso-worker.exe",
        ParentPid = Shell,
        ParentName = "contoso-shell.exe",
        Description = "Contoso background worker",
        Company = "Contoso",
        Path = @"C:\Contoso\contoso-worker.exe",
        CommandLine = "contoso-worker.exe --queue nightly",
        User = @"CONTOSO\service",
        PriorityClass = "Normal",
        CpuPercent = 40,
        ThreadCount = 2,
        HandleCount = 17,
        Threads = [new() { Tid = 7001, State = "Running" }, new() { Tid = 7002, State = "Wait" }],
        Modules =
        [
            new() { Name = "contoso-core.dll", Path = @"C:\Contoso\contoso-core.dll", Version = "2.4.0", Size = 4096 },
            new() { Name = "contoso-net.dll", Path = @"C:\Contoso\contoso-net.dll", Version = "1.0.0", Size = 8192 },
        ],
    };
}

/// <summary>A machine whose processes cannot be read.</summary>
internal sealed class UnreadableProcesses : IProcessSource
{
    public ProcessSnapshot Snapshot() => throw new InvalidOperationException("The processes could not be listed.");

    public ProcessDetail? ReadDetail(int pid) => throw new InvalidOperationException("The process could not be opened.");
}

/// <summary>A machine whose USB tree cannot be walked.</summary>
internal sealed class BrokenUsbInventory : IUsbDeviceInventory
{
    public UsbInventorySnapshot Snapshot => throw new InvalidOperationException("The hubs did not answer.");

    public event EventHandler<UsbInventoryChangedEventArgs>? Changed { add { } remove { } }

    public Task StartAsync(CancellationToken ct) => Task.FromException(new InvalidOperationException("The hubs did not answer."));

    public Task<UsbInventorySnapshot> RefreshAsync(CancellationToken ct) => Task.FromException<UsbInventorySnapshot>(new InvalidOperationException("The hubs did not answer."));

    public Task<UsbDeviceNode?> RefreshDeviceAsync(string instanceId, CancellationToken ct) => Task.FromResult<UsbDeviceNode?>(null);

    public Task<UsbInventorySnapshot> UseNamesAsync(UsbIdsDatabase? names, CancellationToken ct) => RefreshAsync(ct);

    public void Dispose()
    {
    }
}

/// <summary>Two services, changed only as the elevated bridge would change them.</summary>
internal sealed class FakeServices : IServicesCollector
{
    private readonly Dictionary<string, (string Status, string StartMode)> _states = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ContosoSync"] = ("Running", ServiceStartModes.Automatic),
        ["FabrikamIndex"] = ("Stopped", ServiceStartModes.Manual),
    };

    /// <summary>The list cannot be read.</summary>
    public bool Fails { get; init; }

    public IReadOnlyList<ServiceRow> Collect()
    {
        if (Fails) throw new InvalidOperationException("The service control manager did not answer.");
        return
        [
            Row("ContosoSync", "Contoso Sync Service", "Keeps the Contoso folders in step.", pauses: true),
            Row("FabrikamIndex", "Fabrikam Indexer", "Indexes what Fabrikam keeps.", pauses: false),
        ];
    }

    public (string Status, string StartMode)? ReadState(string name) =>
        _states.TryGetValue(name, out var state) ? state : null;

    /// <summary>An elevated run that works, and leaves the service as the bridge would.</summary>
    public ElevatedResult Apply(ElevatedRequest request)
    {
        var operation = request.Operations.Single();
        var name = operation.Args[ElevatedArgs.ServiceName];
        var (status, mode) = _states[name];
        if (operation.Op == ElevatedOps.ServiceSetStartMode) mode = operation.Args[ElevatedArgs.StartMode];
        else status = operation.Op switch
                {
                    ElevatedOps.ServiceStop  => "Stopped",
                    ElevatedOps.ServicePause => "Paused",
                    _                        => "Running",
                };
        _states[name] = (status, mode);
        return new ElevatedResult { Success = true, Message = $"Done: {operation.Op} on {name}." };
    }

    private ServiceRow Row(string name, string display, string description, bool pauses) =>
        new(name, display, description, pauses, _states[name].Status, _states[name].StartMode);
}

/// <summary>The environment variables of a made-up machine, which the page reads and the user-scope writer writes.</summary>
internal sealed class FakeEnvVars : IEnvVarsCollector, IUserEnvVarWriter
{
    public Dictionary<string, string> User { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CONTOSO_HOME"] = @"C:\Contoso",
        ["Path"] = @"C:\Contoso\bin;C:\Fabrikam\tools",
    };

    public Dictionary<string, string> Machine { get; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["FABRIKAM_REGION"] = "north",
    };

    /// <summary>Every write of a user variable, a delete with no value.</summary>
    public List<(string Name, string? Value)> Written { get; } = [];

    /// <summary>The variables cannot be read.</summary>
    public bool Fails { get; init; }

    public EnvVarsBundle CollectAll() => Fails
        ? throw new InvalidOperationException("The environment could not be read.")
        : new(Rows(User, EnvScope.User), Rows(Machine, EnvScope.Machine));

    public void Set(string name, string? value)
    {
        Written.Add((name, value));
        if (value is null) User.Remove(name);
        else User[name] = value;
    }

    private static List<EnvVarRow> Rows(Dictionary<string, string> scope, EnvScope which) =>
        [.. scope.OrderBy(v => v.Key, StringComparer.OrdinalIgnoreCase).Select(v => new EnvVarRow(v.Key, v.Value, which))];
}

/// <summary>A device summary of two cards.</summary>
internal sealed class FakeDeviceSummary : ISystemInfoCollector
{
    /// <summary>The summary cannot be gathered.</summary>
    public bool Fails { get; init; }

    /// <summary>What the operating system card says its edition is, which a test can change under a page that has read it.</summary>
    public string Edition { get; set; } = "Contoso OS 12";

    public SystemInfoSnapshot Collect(LocalAiSetup? localAi = null)
    {
        if (Fails) throw new InvalidOperationException("Windows did not answer.");
        var snapshot = new SystemInfoSnapshot();
        snapshot.Sections.Add(new SystemInfoSection("Operating System", "🪟").Add("Edition", Edition).Add("Secure Boot", "On"));
        snapshot.Sections.Add(new SystemInfoSection("Hardware", "🖥").Add("Processor", "Fabrikam F9, 16 cores").Add("Memory", "64 GB"));
        return snapshot;
    }
}

/// <summary>Two installed programs, neither of which this computer has: nothing is uninstalled or run.</summary>
internal sealed class FakeApps : IInstalledAppSource
{
    /// <summary>The scan fails.</summary>
    public bool Fails { get; init; }

    public AppSource Source => AppSource.Win32;

    /// <summary>Applications installed after the page first scanned, which only a scan made after shows.</summary>
    public List<InstalledApp> Later { get; } = [];

    public Task<IReadOnlyList<InstalledApp>> EnumerateAsync(CancellationToken ct) => Fails
        ? Task.FromException<IReadOnlyList<InstalledApp>>(new InvalidOperationException("The registry could not be read."))
        : Task.FromResult<IReadOnlyList<InstalledApp>>(
        [
            new() { Name = "Contoso Studio", Publisher = "Contoso Ltd", Version = "7.1.0", SizeBytes = 350_000_000, InstallDate = new DateTime(2025, 3, 14) },
            new() { Name = "Fabrikam Reader", Publisher = "Fabrikam", Version = "2.0", SizeBytes = 12_000_000 },
            .. Later,
        ]);

    public Task<AppOperationResult> UninstallAsync(InstalledApp app, CancellationToken ct) =>
        throw new AssertFailedException("Nothing here uninstalls.");
}

/// <summary>The background policy, held in memory: what was set is what is read, and a package never set has Windows deciding.</summary>
internal sealed class FakeBackgroundPolicy : IBackgroundAppAccess
{
    private readonly Dictionary<string, BackgroundAppMode> _modes = new(StringComparer.OrdinalIgnoreCase);

    public BackgroundAppMode Get(string packageFamilyName) =>
        _modes.TryGetValue(packageFamilyName, out var mode) ? mode : BackgroundAppMode.PowerOptimized;

    public bool Set(string packageFamilyName, BackgroundAppMode mode)
    {
        _modes[packageFamilyName] = mode;
        return true;
    }
}

/// <summary>
/// Win32 programs that are made up, which nothing here runs: an uninstall, a modify or a record's removal is written down and changes
/// the list that is read next, and that is all. Contoso Studio can be uninstalled and modified; Fabrikam Reader is a leftover, with
/// neither a folder nor an uninstaller.
/// </summary>
internal sealed class FakePrograms : IInstalledAppSource
{
    private readonly List<InstalledApp> _apps =
    [
        new() { Name = "Contoso Studio", Publisher = "Contoso Ltd", Version = "7.1.0", SizeBytes = 350_000_000,
                UninstallString = "msiexec /x {00000000-0000-0000-0000-000000000001}", ModifyPath = "msiexec /i {00000000-0000-0000-0000-000000000001}" },
        new() { Name = "Fabrikam Reader", Publisher = "Fabrikam", Version = "2.0", SizeBytes = 12_000_000 },
    ];

    public AppSource Source => AppSource.Win32;

    public List<string> Uninstalled { get; } = [];
    public List<string> Modified { get; } = [];
    public List<string> RecordsRemoved { get; } = [];

    public Task<IReadOnlyList<InstalledApp>> EnumerateAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<InstalledApp>>([.. _apps]);

    public Task<AppOperationResult> UninstallAsync(InstalledApp app, CancellationToken ct)
    {
        Uninstalled.Add(app.Name);
        _apps.RemoveAll(a => a.Name == app.Name);
        return Task.FromResult(AppOperationResult.Ok);
    }

    public Task<AppOperationResult> ModifyAsync(InstalledApp app, CancellationToken ct)
    {
        Modified.Add(app.Name);
        return Task.FromResult(AppOperationResult.Ok);
    }

    public Task<bool> DeleteRecordAsync(InstalledApp app, CancellationToken ct)
    {
        RecordsRemoved.Add(app.Name);
        _apps.RemoveAll(a => a.Name == app.Name);
        return Task.FromResult(true);
    }
}

/// <summary>
/// One Store app, Contoso Camera, on a made-up package manager with two drives and two add-ons: every operation on it is written down
/// and none reaches Windows — nothing is moved, repaired, reset, stopped or removed from this computer.
/// </summary>
internal sealed class FakeStorePackages : IInstalledAppSource, IStoreAppOperations
{
    private readonly List<AppAddOn> _addOns =
    [
        new("Contoso Camera Filters Pack", "Contoso Ltd", "1.0.0.0", "Contoso.Camera.Filters_1.0.0.0_x64__8wekyb3d8bbwe", 4_000_000),
        new("Contoso Camera Themes", "Contoso Ltd", "1.0.0.0", "Contoso.Camera.Themes_1.0.0.0_x64__8wekyb3d8bbwe", 1_000_000),
    ];

    private readonly List<InstalledApp> _apps =
    [
        new()
        {
            Name = "Contoso Camera", Publisher = "Contoso Ltd", Version = "1.2.0.0", SizeBytes = 5_000_000, Source = AppSource.Store,
            InstallLocation = @"C:\Program Files\WindowsApps\Contoso.Camera_1.2.0.0_x64__8wekyb3d8bbwe",
            PackageFullName = "Contoso.Camera_1.2.0.0_x64__8wekyb3d8bbwe", PackageFamilyName = "Contoso.Camera_8wekyb3d8bbwe",
        },
    ];

    public AppSource Source => AppSource.Store;

    public List<string> Uninstalled { get; } = [];
    public List<string> Moved { get; } = [];
    public List<string> Repaired { get; } = [];
    public List<string> Reset { get; } = [];
    public List<string> Terminated { get; } = [];
    public List<string> AddOnsRemoved { get; } = [];

    /// <summary>Add-ons that arrive after the page first looked, which only a scan made after shows.</summary>
    public void InstallAddOn(string name) => _addOns.Add(new(name, "Contoso Ltd", "1.0.0.0", $"{name.Replace(' ', '.')}_1.0.0.0_x64__8wekyb3d8bbwe", 1_000_000));

    public Task<IReadOnlyList<InstalledApp>> EnumerateAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<InstalledApp>>([.. _apps]);

    public Task<AppOperationResult> UninstallAsync(InstalledApp app, CancellationToken ct)
    {
        Uninstalled.Add(app.Name);
        _apps.RemoveAll(a => a.Name == app.Name);
        return Task.FromResult(AppOperationResult.Ok);
    }

    public Task<IReadOnlyList<AppVolume>> GetVolumesAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AppVolume>>(
    [
        new(@"{00000000-0000-0000-0000-00000000000c}", @"C:\", @"C:\Program Files\WindowsApps", true, 200_000_000_000),
        new(@"{00000000-0000-0000-0000-00000000000d}", @"D:\", @"D:\WindowsApps", false, 500_000_000_000),
    ]);

    public Task<AppOperationResult> MoveAsync(InstalledApp app, AppVolume target, CancellationToken ct)
    {
        Moved.Add(target.MountPoint);
        return Task.FromResult(AppOperationResult.Ok);
    }

    public Task<AppOperationResult> RepairAsync(InstalledApp app, CancellationToken ct)
    {
        Repaired.Add(app.Name);
        return Task.FromResult(AppOperationResult.Ok);
    }

    public Task<AppOperationResult> ResetAsync(InstalledApp app, CancellationToken ct)
    {
        Reset.Add(app.Name);
        return Task.FromResult(AppOperationResult.Ok);
    }

    public Task<int> TerminateAsync(InstalledApp app, CancellationToken ct)
    {
        Terminated.Add(app.Name);
        return Task.FromResult(2);
    }

    public Task<IReadOnlyList<AppAddOn>> GetAddOnsAsync(InstalledApp app, CancellationToken ct) => Task.FromResult<IReadOnlyList<AppAddOn>>([.. _addOns]);

    public Task<AppOperationResult> RemoveAddOnAsync(AppAddOn addOn, CancellationToken ct)
    {
        AddOnsRemoved.Add(addOn.Name);
        _addOns.RemoveAll(a => a.PackageFullName == addOn.PackageFullName);
        return Task.FromResult(AppOperationResult.Ok);
    }
}
