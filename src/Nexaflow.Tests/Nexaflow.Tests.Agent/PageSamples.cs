using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.Compressed.ViewModels;
using Nexaflow.Features.Console;
using Nexaflow.Features.Console.ViewModels;
using Nexaflow.Features.Network;
using Nexaflow.Features.Network.ViewModels;
using Nexaflow.Features.Processes.Services;
using Nexaflow.Features.Processes.ViewModels;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Features.Serial.ViewModels;
using Nexaflow.Features.SystemInfo.Services;
using Nexaflow.Features.SystemInfo.ViewModels;
using Nexaflow.Features.UsbProbe;
using Nexaflow.Features.UsbProbe.ViewModels;
using Nexaflow.Features.VirtualDisk.ViewModels;
using Nexaflow.Features.WindowsApps.Services;
using Nexaflow.Features.WindowsApps.ViewModels;
using Nexaflow.Features.WindowsRegistry.ViewModels;
using Nexaflow.Features.WindowsSearch.ViewModels;
using Nexaflow.Features.Wsl;
using Nexaflow.Features.Wsl.Services;
using Nexaflow.Features.Wsl.ViewModels;
using Nexaflow.FilePane;
using Nexaflow.IO.Common.Hardware;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Terminal.Shells;
using Nexaflow.IO.Usb.Inventory;
using Nexaflow.IO.Usb.Naming;
using Nexaflow.IO.Usb.Tools;

using Nexaflow.Tests.Features.Console;
using Nexaflow.Tests.Features.UsbProbe;
using Nexaflow.Tests.Features.WindowsSearch;
using Nexaflow.Tests.Fixtures;

using NSubstitute;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// How a page is opened for the agent suites: its kind, and the parameters the app opens it with — a file of the shared sample corpus
/// for a viewer. A page reads what it shows on being shown, and says when it has (<see cref="IPageViewModel.IsContextReady"/>): the
/// agent is asked about what it has read.
/// </summary>
internal sealed record PageSample(string PageKind, IReadOnlyDictionary<string, string> Params)
{
    /// <summary>For a page that reads or changes the machine: its view-model built on doubles, so what the machine holds is what a
    /// test says and nothing is done to it. Null for a page opened exactly as the app opens it.</summary>
    public Func<WorkspaceRuntime, IPageViewModel>? OnDoubles { get; init; }

    /// <summary>For a file pane over a folder a viewlet shows over: the name of that viewlet's view-model, the one this sample
    /// is for. Null for any other sample.</summary>
    public string? Viewlet { get; init; }
}

/// <summary>
/// Every page the agent suites can open. A page kind that is not here has no tools to name yet: its <c>open:</c> key is on the
/// ratchet, and the day it is added its tools appear as keys of their own (<see cref="AgentCoverageKeys"/>).
/// </summary>
internal static class PageSamples
{
    /// <summary>The JSON page over a file of the <c>json</c> sample set.</summary>
    public static PageSample Json(string file = "object.json") => new(
        "Json",
        new Dictionary<string, string> { ["path"] = TestSampleData.Path("json", file) });

    /// <summary>The PDF reader over a file of the <c>pdf</c> sample set.</summary>
    public static PageSample Pdf(string file = "outline.pdf") => new(
        "Pdf",
        new Dictionary<string, string> { ["path"] = TestSampleData.Path("pdf", file) });

    /// <summary>The DICOM viewer over a file of the <c>dicom</c> sample set.</summary>
    public static PageSample Dicom(string file = "cine.dcm") => new(
        "Dicom",
        new Dictionary<string, string> { ["path"] = TestSampleData.Path("dicom", file) });

    /// <summary>The picture viewer over the first pictures of the <c>images</c> sample set.</summary>
    public static PageSample Images(int count = 3) => new(
        "Images",
        new Dictionary<string, string> { ["paths"] = string.Join('|', TestSampleData.Files("images").Order(StringComparer.Ordinal).Take(count)) });

    /// <summary>The Scratchpad, which opens on no file.</summary>
    public static PageSample Scratchpad() => new("Scratchpad", new Dictionary<string, string>());

    /// <summary>The file pane over a folder of the shared samples: the <c>json</c> set.</summary>
    public static PageSample FileSystem(string set = "json") => new(
        "FileSystem",
        new Dictionary<string, string> { ["mode"] = "path", ["path"] = TestSampleData.Path(set) });

    /// <summary>The text editor over a file of the <c>text</c> sample set.</summary>
    public static PageSample Text(string file = "long_lf.txt") => OverFile("Text", "text", file);

    /// <summary>The code editor over a file of the <c>code</c> sample set.</summary>
    public static PageSample Code(string file = "hello.cs") => OverFile("Code", "code", file);

    /// <summary>The hex viewer over a file of the <c>binary</c> sample set.</summary>
    public static PageSample Hex(string file = "png_header.bin") => OverFile("Hex", "binary", file);

    /// <summary>The web page over a file of the <c>code</c> sample set.</summary>
    public static PageSample Html(string file = "page.html") => OverFile("Html", "code", file);

    /// <summary>The SVG viewer over a file of the <c>svg</c> sample set.</summary>
    public static PageSample Svg(string file = "sample.svg") => OverFile("Svg", "svg", file);

    /// <summary>The table page over a file of the <c>tabular</c> sample set.</summary>
    public static PageSample Tabular(string file = "comma_header.csv") => OverFile("Tabular", "tabular", file);

    /// <summary>The notebook page over a file of the <c>notebook</c> sample set.</summary>
    public static PageSample Notebook(string file = "notebook.ipynb") => OverFile("Notebook", "notebook", file);

    /// <summary>The email viewer over a file of the <c>email</c> sample set.</summary>
    public static PageSample Email(string file = "simple.eml") => OverFile("Email", "email", file);

    /// <summary>The HDF5 viewer over a file of the <c>hdf5</c> sample set.</summary>
    public static PageSample Hdf5(string file = "experiment.h5") => OverFile("Hdf5", "hdf5", file);

    /// <summary>The font viewer over a face of the <c>font</c> sample set.</summary>
    public static PageSample Font(string file = "nexaflow-test.ttf") => new(
        "Font",
        new Dictionary<string, string> { ["paths"] = TestSampleData.Path("font", file) });

    /// <summary>The audio player on a queue of the <c>audio</c> sample set.</summary>
    public static PageSample Audio() => new(
        "Audio",
        new Dictionary<string, string> { ["paths"] = string.Join('|', TestSampleData.Path("audio", "tone_mono.wav"), TestSampleData.Path("audio", "tone_stereo.wav")) });

    /// <summary>The video player over a file of the <c>video-formats</c> sample set.</summary>
    public static PageSample Video(string file = "pattern.mkv") => OverFile("Video", "video-formats", file);

    /// <summary>The 3D viewer over a model of the <c>model3d</c> sample set.</summary>
    public static PageSample Model3D(string file = "cube.stl") => OverFile("Model3D", "model3d", file);

    /// <summary>The executable inspector over a program this build made: it is read, never run.</summary>
    public static PageSample Executable() => new(
        "Executable",
        new Dictionary<string, string> { ["path"] = typeof(TestSampleData).Assembly.Location });

    /// <summary>The archive page over a file of the <c>archive</c> sample set.</summary>
    public static PageSample Compressed(string file = "sample.zip") => OverFile("Compressed", "archive", file);

    /// <summary>The archive page over its own copy of <c>sample.zip</c>, in a folder of the test's own, with the shell's pickers the
    /// test's: for what writes the archive or a folder beside it.</summary>
    public static PageSample CompressedOnACopy(DoubledShell shell)
    {
        var original = Compressed().Params["path"];
        var copy = System.IO.Path.Combine(TestTemp.CreateSubdirectory("agent-archive-").FullName, System.IO.Path.GetFileName(original));
        File.Copy(original, copy);
        return new("Compressed", new Dictionary<string, string> { ["path"] = copy })
        {
            OnDoubles = runtime =>
            {
                var doubled = Doubled(shell, runtime);
                doubled.FileSystems.Returns(runtime.ShellServices.FileSystems);
                return new CompressedViewModel(copy, doubled, VirtualFileSystem.Instance);
            },
        };
    }

    /// <summary>The disk image page over its own copy of the floppy image, with the shell a test's: its pickers answered and its
    /// elevated runs recorded, so that what mounts or extracts it is the test's to see.</summary>
    public static PageSample VirtualDiskOnACopy(DoubledShell shell)
    {
        var original = VirtualDisk().Params["path"];
        var copy = System.IO.Path.Combine(TestTemp.CreateSubdirectory("agent-disk-").FullName, System.IO.Path.GetFileName(original));
        File.Copy(original, copy);
        return new("VirtualDisk", new Dictionary<string, string> { ["path"] = copy })
        {
            OnDoubles = runtime =>
            {
                var doubled = Doubled(shell, runtime);
                doubled.FileSystems.Returns(runtime.ShellServices.FileSystems);
                return new VirtualDiskViewModel(copy, doubled, VirtualFileSystem.Instance);
            },
        };
    }

    /// <summary>The disk image page over an image of the <c>disk-formats</c> sample set: it is read, never mounted.</summary>
    public static PageSample VirtualDisk(string file = "floppy.vhd") => OverFile("VirtualDisk", "disk-formats", file);

    /// <summary>The picture editor over a picture of the <c>images</c> sample set, which it reads and leaves alone.</summary>
    public static PageSample Artist() => new(
        "Artist",
        new Dictionary<string, string> { ["path"] = TestSampleData.Files("images").Order(StringComparer.Ordinal).First() });

    /// <summary>The writing page over a Markdown document, written as it is typed.</summary>
    public static PageSample Writing(string file = "mermaid-journey.md") => OverFile("Writing", "markdown", file);

    /// <summary>The writing page over a rich-text document, written as formatting, whose units are paragraphs.</summary>
    public static PageSample RichText(string file = "sample.rtf") => OverFile("Writing", "rtf", file);

    /// <summary>The graph page over the graph of a product folder of its own (<see cref="ProductFixture"/>).</summary>
    public static PageSample GraphViewer() => new(
        "GraphViewer",
        new Dictionary<string, string> { ["path"] = ProductFixture.GraphFile(ProductFixture.Create()) });

    /// <summary>The Solver, which opens on no file.</summary>
    public static PageSample Solver() => new("Solver", new Dictionary<string, string>());

    /// <summary>The process list over made-up processes.</summary>
    public static PageSample Processes(IProcessSource? source = null, DoubledShell? shell = null) => new("Processes", None())
    {
        OnDoubles = runtime => new ProcessesViewModel(Doubled(shell, runtime), source ?? SampleProcesses.Running()),
    };

    /// <summary>One process's details, over made-up processes; the one of <paramref name="pid"/> where a test has a process of its own.</summary>
    public static PageSample ProcessDetail(IProcessSource? source = null, DoubledShell? shell = null, int? pid = null) => new(
        "ProcessDetail",
        new Dictionary<string, string> { ["pid"] = (pid ?? SampleProcesses.Worker).ToString() })
    {
        OnDoubles = runtime => new ProcessDetailViewModel(Doubled(shell, runtime), pid ?? SampleProcesses.Worker, source ?? SampleProcesses.Running()),
    };

    /// <summary>The device summary of a made-up device, with no model of its own to describe.</summary>
    public static PageSample SystemInfo(ISystemInfoCollector? collector = null) => new("SystemInfo", None())
    {
        OnDoubles = runtime => new SystemInfoViewModel(Doubled(null, runtime), Substitute.For<IAIService>(), collector ?? new FakeDeviceSummary()),
    };

    /// <summary>The services page over two made-up services.</summary>
    public static PageSample SystemServices(IServicesCollector? services = null, DoubledShell? shell = null) => new("SystemServices", None())
    {
        OnDoubles = runtime => new ServicesViewModel(Doubled(shell, runtime), services ?? new FakeServices()),
    };

    /// <summary>The environment variables of a made-up machine.</summary>
    public static PageSample SystemEnvVars(FakeEnvVars? variables = null, DoubledShell? shell = null)
    {
        var held = variables ?? new FakeEnvVars();
        return new("SystemEnvVars", None()) { OnDoubles = runtime => new EnvironmentVariablesViewModel(Doubled(shell, runtime), held, held) };
    }

    /// <summary>The installed-apps page over two made-up programs.</summary>
    public static PageSample WindowsApps(FakeApps? apps = null, DoubledShell? shell = null) => new("WindowsApps", None())
    {
        OnDoubles = runtime => new WindowsAppsViewModel(Doubled(shell, runtime), new InstalledAppsService([apps ?? new FakeApps()], new FakeBackgroundPolicy())),
    };

    /// <summary>The installed-apps page over made-up sources — <see cref="FakePrograms"/> and <see cref="FakeStorePackages"/>, which write
    /// down what is done to them and change nothing on this computer — with the background policy held in memory.</summary>
    public static PageSample WindowsApps(IReadOnlyList<IInstalledAppSource> sources, FakeBackgroundPolicy policy, DoubledShell? shell = null) => new("WindowsApps", None())
    {
        OnDoubles = runtime => new WindowsAppsViewModel(Doubled(shell, runtime), new InstalledAppsService(sources, policy)),
    };

    /// <summary>The registry page as the app opens it, at the top of the user's hive or rooted at a key under it: only read,
    /// unless a test writes under a key of its own.</summary>
    public static PageSample Registry(string? key = null) => new(
        "WindowsRegistry",
        key is null ? new Dictionary<string, string> { ["hive"] = "HKCU" } : new Dictionary<string, string> { ["hive"] = "HKCU", ["path"] = key });

    /// <summary>The registry page rooted at a key of the test's own under the user's hive, with the shell a test's: what asks the
    /// person is answered, and what is shown is recorded.</summary>
    public static PageSample RegistryDoubled(string key, DoubledShell shell) => new(
        "WindowsRegistry",
        new Dictionary<string, string> { ["hive"] = "HKCU", ["path"] = key })
    {
        OnDoubles = runtime =>
        {
            var page = new RegistryViewModel(Doubled(shell, runtime));
            page.RootAt($@"HKCU\{key}");
            return page;
        },
    };

    /// <summary>The network page as the app opens it, over this computer's own adapters: it sends nothing until Discover is pressed, which
    /// no test does here — a sweep is run over <see cref="Network(FakeNetwork, NetworkConfig?, DoubledShell?)"/>.</summary>
    public static PageSample Network() => new("Network", None());

    /// <summary>The network page over a made-up network: one adapter, one layer, and a wire that records what the guard lets through and
    /// sends none of it. Held to <paramref name="config"/> — its kill switch and limits — as the app's own page is.</summary>
    public static PageSample Network(FakeNetwork network, NetworkConfig? config = null, DoubledShell? shell = null) => new("Network", None())
    {
        OnDoubles = runtime =>
        {
            var held = config ?? new NetworkConfig();
            return new NetworkViewModel(network.Layers, [], held, Doubled(shell, runtime), network.Discovery(held));
        },
    };

    /// <summary>The USB page over a made-up bus: nothing of this computer's is read.</summary>
    public static PageSample UsbProbe(IUsbDeviceInventory? inventory = null, DoubledShell? shell = null, string location = "1-2") => new("UsbProbe", None())
    {
        OnDoubles = runtime => new UsbProbeViewModel(inventory ?? SampleUsb(), NoUsbNames(), new UsbProbeConfig { CheckDeviceNamesMonthly = false },
                                                     [], Doubled(shell, runtime), location),
    };

    /// <summary>The page of the made-up bus's monitor, with a live tool of the test's.</summary>
    public static PageSample UsbDevice(IUsbToolProvider? provider = null, IUsbDeviceInventory? inventory = null, DoubledShell? shell = null,
                                       string target = "1-2.4") => new("UsbDevice", new Dictionary<string, string> { ["device"] = target })
    {
        OnDoubles = runtime => new UsbDeviceViewModel(inventory ?? SampleUsb(), NoUsbNames(),
                                                      [new FakeHandle<IUsbToolProvider>(provider ?? SampleTools(), "sample")],
                                                      Doubled(shell, runtime), new FakeBroker(), target),
    };

    /// <summary>The sample monitor's first function, which the sample tool works on.</summary>
    public static string MonitorFunction { get; } = UsbProbeSamples.LgId.Replace("9A39", "9A39&MI_00");

    public static FakeProvider SampleTools(FakeTool? tool = null) => new("sample", (device, _) =>
        device.InstanceId == UsbProbeSamples.LgId ? [tool ?? new FakeTool("sample", MonitorFunction)] : []);

    private static FakeUsbInventory SampleUsb() => new(UsbProbeSamples.Machine());

    private static UsbIdsStore NoUsbNames() => new(TestTemp.CreateSubdirectory("agent-usb-").FullName, () => null);

    /// <summary>The Console over a shell that is not there: what it is sent, and what a test says it writes.</summary>
    public static PageSample CommandPrompt(FakeTerminal? terminal = null, string? folder = null, ConsoleConfig? config = null) => new("Console", None())
    {
        OnDoubles = runtime => new ConsoleViewModel(config ?? new ConsoleConfig(),
                                                    (terminal ?? new FakeTerminal()).AsCmd(folder ?? TestTemp.CreateSubdirectory("agent-cmd-").FullName),
                                                    VirtualFileSystem.Instance, runtime.ShellServices, Substitute.For<IAIService>(), null),
    };

    /// <summary>The folder of the distro that is not there, which the WSL shell's sample starts in.</summary>
    public const string DistroHome = TerminalFiles.Distro + @"\home\contoso";

    /// <summary>The WSL shell over a distro that is not there, its files none.</summary>
    public static PageSample DistroShell(FakeTerminal? terminal = null, DoubledShell? doubled = null, WslConfig? configured = null,
                                                    IProgramHost? programs = null) => new("WslShell", new Dictionary<string, string> { ["path"] = DistroHome })
    {
        OnDoubles = runtime =>
        {
            var files  = TerminalFiles.With(terminal ?? new FakeTerminal());
            if (programs is not null) files.GetProgramHost(Arg.Any<string>()).Returns(programs);
            var shell  = Doubled(doubled, runtime);
            var listed = EmptyFileSystems();
            shell.FileSystems.Returns(listed);
            var config = configured ?? new WslConfig();
            return new WslShellViewModel(TerminalShellRoute.ForLocationShell(files, DistroHome), shell, Substitute.For<IAIService>(),
                                         config, new FolderSyncs(config, shell, files));
        },
    };

    /// <summary>The serial terminal on COM7 of a machine with two made-up ports, its far end a test's.</summary>
    public static PageSample SerialTerminal(FakeSerialEnd? end = null, DoubledShell? shell = null) => new("Serial", new Dictionary<string, string> { ["port"] = "COM7" })
    {
        OnDoubles = runtime => new SerialViewModel(end ?? new FakeSerialEnd(),
                                                   () => [new SerialPortInfo("COM7", "Contoso bridge", null), new SerialPortInfo("COM9", null, null)],
                                                   Doubled(shell, runtime), "COM7"),
    };

    /// <summary>The log viewer over a file of the <c>logs</c> sample set.</summary>
    public static PageSample Logs(string file = "app_structured.log") => OverFile("Logs", "logs", file);

    /// <summary>The Help pane, on its index unless a page kind is named.</summary>
    public static PageSample HelpPane(string? topic = null) =>
        new("Help", topic is null ? None() : new Dictionary<string, string> { ["topic"] = topic });

    /// <summary>A search of a folder of the test's own, over an index that holds what the test says.</summary>
    public static PageSample SearchTab(FakeSearchIndex? index = null, string? root = null, string query = "")
    {
        var folder = root ?? TestTemp.CreateSubdirectory("agent-search-").FullName;
        return new("Search", new Dictionary<string, string> { ["query"] = query, ["root"] = folder })
        {
            OnDoubles = runtime => new SearchViewModel(query, folder, [], runtime.ShellServices, index ?? new FakeSearchIndex()),
        };
    }

    /// <summary>The project list over a projects folder of the test's own.</summary>
    public static PageSample ProjectList(ProjectsConfig? config = null)
    {
        var settings = config ?? ProjectFixture.Create();
        return new("Projects", None()) { OnDoubles = runtime => new ProjectsViewModel(settings, runtime.ShellServices) };
    }

    /// <summary>One project's page, opened by its folder.</summary>
    public static PageSample ProjectPage(string? folder = null) =>
        new("ProjectDetail", new Dictionary<string, string> { ["path"] = folder ?? ProjectFixture.FolderOf(ProjectFixture.Create()) });

    /// <summary>One project's page over a projects folder of the test's own, in the shell <paramref name="shell"/> answers for: the questions the
    /// page puts to the person are answered by the test.</summary>
    public static PageSample ProjectPageOver(ProjectsConfig config, DoubledShell? shell = null, string folder = ProjectFixture.Folder) =>
        new("ProjectDetail", None())
        {
            OnDoubles = runtime => new ProjectDetailViewModel(new ProjectOperations(config, config.ProjectDirectory), config, folder, Doubled(shell, runtime), runtime.Assistant),
        };

    /// <summary>The Product page over a product folder of the test's own.</summary>
    public static PageSample ProductPage(string? root = null) =>
        new("ProductManager", new Dictionary<string, string> { ["path"] = root ?? ProductFixture.Create() });

    /// <summary>The graph search results over a product folder of the test's own.</summary>
    public static PageSample ProductResults(string? root = null, string query = "Circle") =>
        new("ProductSearch", new Dictionary<string, string> { ["path"] = root ?? ProductFixture.Create(), ["query"] = query });

    /// <summary>The Product page over the product at <paramref name="root"/>, on a shell whose prompts and opened tabs the test sees and answers.</summary>
    public static PageSample ProductPageOver(string root, DoubledShell shell) =>
        new("ProductManager", new Dictionary<string, string> { ["path"] = root })
        {
            OnDoubles = runtime => new Nexaflow.Features.ProductManager.ViewModels.ProductViewModel(
                new Nexaflow.Services.Initiatives.Product.Services.ProductStore(root),
                new Nexaflow.Services.Initiatives.Product.Services.ProductGit(root), root, Doubled(shell, runtime)),
        };

    /// <summary>The search results page over the product at <paramref name="root"/>, on a shell whose opened tabs the test sees.</summary>
    public static PageSample ProductResultsOver(string root, DoubledShell shell, string query = "Circle") =>
        new("ProductSearch", new Dictionary<string, string> { ["path"] = root, ["query"] = query })
        {
            OnDoubles = runtime => new Nexaflow.Features.ProductManager.ViewModels.ProductSearchViewModel(root, query, Doubled(shell, runtime)),
        };

    /// <summary>The snaplink integrity page over a product folder of the test's own.</summary>
    public static PageSample ProductIntegrity(string? root = null) =>
        new("ProductIntegrity", new Dictionary<string, string> { ["path"] = root ?? ProductFixture.Create() });

    /// <summary>The browser of the workspace's saved conversations.</summary>
    public static PageSample AiChat() => new("AIChat", None());

    /// <summary>A conversation: the saved one named, or a new one.</summary>
    public static PageSample Conversation(string? conversationId = null) =>
        new("Conversation", conversationId is null ? None() : new Dictionary<string, string> { ["conversationId"] = conversationId });

    /// <summary>The file pane over a folder of the test's own.</summary>
    public static PageSample Folder(string path) => new("FileSystem", new Dictionary<string, string> { ["mode"] = "path", ["path"] = path });

    /// <summary>The file pane over a repository (<see cref="GitFixture"/>), which the Git viewlet shows over.</summary>
    public static PageSample GitRepository(string? folder = null) => Folder(folder ?? GitFixture.Create()) with { Viewlet = "GitViewletViewModel" };

    /// <summary>The file pane over a .NET project, which the dotnet viewlet shows over. A test that runs the SDK on it makes the
    /// project with a <see cref="DotnetFixture"/>; the one made otherwise is only ever read.</summary>
    public static PageSample DotnetProject(string? folder = null) => Folder(folder ?? BareProject()) with { Viewlet = "DotnetViewletViewModel" };

    /// <summary>The file pane over a product folder (<see cref="ProductFixture"/>), which the Product viewlet shows over.</summary>
    public static PageSample ProductFolder(string? root = null) => Folder(root ?? ProductFixture.Create()) with { Viewlet = "ProductViewletViewModel" };

    /// <summary>The file pane over a folder with an AI summary written for it, which the AI summary viewlet shows over.</summary>
    public static PageSample SummarisedFolder(string? folder = null) => Folder(folder ?? Summarised()) with { Viewlet = "AiSummaryViewletViewModel" };

    private static string Summarised()
    {
        var folder = TestTemp.CreateSubdirectory("agent-summary-").FullName;
        new ProjectOperations(new ProjectsConfig()).WriteDirectorySummary(folder, "Ships the drop router.");
        return folder;
    }

    /// <summary>One sample for each viewlet that gives the assistant a surface of its own: the file pane over a folder it shows over.</summary>
    public static IReadOnlyList<PageSample> Viewlets => _viewlets ??= [GitRepository(), DotnetProject(), ProductFolder(), SummarisedFolder()];

    private static IReadOnlyList<PageSample>? _viewlets;

    private static string BareProject()
    {
        var folder = TestTemp.CreateSubdirectory("agent-project-").FullName;
        File.WriteAllText(System.IO.Path.Combine(folder, "Widgets.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        // No package source: the check the viewlet makes of a project it shows has nowhere to fetch from.
        File.WriteAllText(System.IO.Path.Combine(folder, "NuGet.config"), "<configuration><packageSources><clear /></packageSources></configuration>");
        return folder;
    }

    /// <summary>File systems whose panes list nothing, for a page over a place that is not there.</summary>
    private static IFileSystems EmptyFileSystems()
    {
        var source = Substitute.For<IFilePaneSource>();
        source.OpenFolderAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
              .Returns(call => ValueTask.FromResult<FilePaneFolder?>(new FilePaneFolder { Path = call.Arg<string>() }));
        source.ListAsync(Arg.Any<FilePaneFolder>(), Arg.Any<FilePaneRead>(), Arg.Any<CancellationToken>())
              .Returns(_ => AsyncEnumerable.Empty<FilePaneItem>());
        source.CrumbsOf(Arg.Any<string>()).Returns([]);
        var fileSystems = Substitute.For<IFileSystems>();
        fileSystems.CreatePane(Arg.Any<FileReach>()).Returns(_ => new FilePaneModel(source, Substitute.For<IFilePaneHost>()));
        return fileSystems;
    }

    private static Dictionary<string, string> None() => [];

    private static IShellServices Doubled(DoubledShell? shell, WorkspaceRuntime runtime) => (shell ?? new DoubledShell()).Over(runtime.ShellServices);

    /// <summary>A page opened on one file, named by its <c>path</c>.</summary>
    private static PageSample OverFile(string kind, string set, string file) =>
        new(kind, new Dictionary<string, string> { ["path"] = TestSampleData.Path(set, file) });

    /// <summary>The same page over its own copy of the file, in a folder of the test's own: for a tool that writes it.</summary>
    public static PageSample OnACopy(this PageSample sample)
    {
        var original = sample.Params["path"];
        var copy = System.IO.Path.Combine(TestTemp.CreateSubdirectory("agent-").FullName, System.IO.Path.GetFileName(original));
        File.Copy(original, copy);
        return sample with { Params = new Dictionary<string, string>(sample.Params) { ["path"] = copy } };
    }

    /// <summary>One sample for each page kind the suites can open, and both kinds of document the writing page's tools differ by. Made when
    /// first asked for: the graph page's is a product folder built for it.</summary>
    public static IReadOnlyList<PageSample> All => _all ??=
    [
        Json(), Pdf(), Dicom(), Images(), Scratchpad(), FileSystem(),
        Text(), Code(), Hex(), Html(), Svg(), Tabular(), Notebook(), Email(), Font(), Hdf5(),
        Audio(), Video(), Model3D(), Executable(), Compressed(), VirtualDisk(),
    Artist(), Writing(), RichText(), GraphViewer(), Solver(),
        Processes(), ProcessDetail(), SystemInfo(), SystemServices(), SystemEnvVars(),
        WindowsApps(), Registry(), Network(), UsbDevice(), UsbProbe(),
        CommandPrompt(), DistroShell(), SerialTerminal(), Logs(), HelpPane(),
        SearchTab(), ProjectList(), ProjectPage(), ProductPage(), ProductResults(), ProductIntegrity(),
        AiChat(), Conversation(),
    ];

    private static IReadOnlyList<PageSample>? _all;
}
