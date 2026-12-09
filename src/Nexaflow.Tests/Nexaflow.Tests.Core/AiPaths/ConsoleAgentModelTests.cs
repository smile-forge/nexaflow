using System.Reflection;
using System.Windows.Threading;
using Nexaflow.Features.Common;
using Nexaflow.Features.Console;
using Nexaflow.Features.Wsl;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Location.Wsl;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.AiPaths;

/// <summary>
/// Telling the assistant what to do in a terminal page, whole: a real model, the real <c>run_command</c>, a real shell, the page opened
/// as the app opens it (its registration). The answer is on the first line of a file longer than the screen, so it is found only if the
/// command ran in that shell, in that folder, and all it printed came back.
/// </summary>
[TestClass]
[DoNotParallelize]
[TestCategory("OwnedModel")]
[TestCategory("Interactive")]
[CoversNode("console-routing-group")]
public sealed class ConsoleAgentModelTests
{
    private const string Code = "PELICAN-4417";

    private static readonly string Facts =
        string.Join("\n", Enumerable.Range(1, 80).Select(n => n == 1 ? $"code {Code}" : $"filler line {n}")) + "\n";

    [ClassCleanup]
    public static Task Stop() => OwnedModelHarness.StopAsync();

    /// <summary>A shell with a UI thread of its own, which is all the terminal asks of one here.</summary>
    public class UiThreadShell : DispatchProxy
    {
        public Dispatcher Ui { get; set; } = null!;

        /// <summary>A clipboard that holds nothing, as every shell has one.</summary>
        private Nexaflow.Interaction.IShellClipboard Clipboard { get; } = NSubstitute.Substitute.For<Nexaflow.Interaction.IShellClipboard>();

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IShellServices.RunOnUiAsync))
            {
                if (args![0] is Action action) return Ui.InvokeAsync(action).Task;
                var asked = (Delegate)args[0]!;
                return Ui.CheckAccess() ? asked.DynamicInvoke() : Ui.Invoke(() => asked.DynamicInvoke());
            }
            if (method.Name == "get_" + nameof(IShellServices.Clipboard)) return Clipboard;
            var returns = method.ReturnType;
            if (returns == typeof(Task)) return Task.CompletedTask;
            return returns != typeof(void) && returns.IsValueType ? Activator.CreateInstance(returns) : null;
        }
    }

    private sealed class NoSecrets : ISecretStore
    {
        public string? Read(string target) => null;
        public void Write(string target, string? userName, string secret) { }
        public bool Delete(string target) => false;
    }

    [TestMethod]
    [Timeout(300_000, CooperativeCancellation = true)]
    public async Task InCmd_TheAssistantRunsWhatIsAskedAndReadsAllItPrinted()
    {
        var model  = new RecordingModel(await OwnedModelHarness.ModelAsync());
        var folder = TestTemp.CreateSubdirectory("nexa-agent-console-").FullName;
        await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(folder, "facts.txt"), Facts.Replace("\n", "\r\n"));

        await AsksAsync(model, (shell, ai) => new ConsoleTabRegistration(new ConsoleConfig(), shell, ai, VirtualFileSystem.Instance), folder, null);
    }

    [TestMethod]
    [TestCategory("Wsl")]
    [Timeout(300_000, CooperativeCancellation = true)]
    public async Task InADistrosShell_TheAssistantRunsWhatIsAskedAndReadsAllItPrinted()
    {
        var provider = new WslLocationProvider();
        var distros  = await provider.DiscoverAsync(CancellationToken.None);
        if (distros.Count == 0) Assert.Inconclusive("WSL has no distro installed on this machine.");
        var model = new RecordingModel(await OwnedModelHarness.ModelAsync());

        var registry = new LocationProviderRegistry();
        registry.Register(provider);
        await using var pool = new LocationSessionPool(registry, new StoredCredentialSource(new NoSecrets()));
        var set   = pool.Acquire([distros[0]]);
        var files = new LocationFileSystem(VirtualFileSystem.Instance);
        files.RegisterLocation(set.Mounts[0]);

        var folder = $@"{set.Mounts[0].Root}\tmp\nexaflow-agent-{Guid.NewGuid():N}";
        await files.CreateDirectoryAsync(folder);
        try
        {
            await files.WriteAllTextAsync($@"{folder}\facts.txt", Facts);
            // bash writes its history to HISTFILE as it exits: nowhere, for this one.
            await AsksAsync(model, (shell, ai) => new WslShellTabRegistration(shell, ai, files, new WslConfig(), new Nexaflow.Features.Wsl.Services.FolderSyncs(new WslConfig(), shell, files)), folder, "export HISTFILE=/dev/null");
        }
        finally
        {
            await files.DeleteAsync(folder, recursive: true);
            pool.Release(set);
        }
    }

    /// <summary>Opens the page <paramref name="registration"/> makes on <paramref name="folder"/>, on a UI thread of its own, and asks the
    /// assistant there for the code.</summary>
    private static async Task AsksAsync(RecordingModel model, Func<IShellServices, IAIService, IPageRegistration> registration,
                                        string folder, string? first)
    {
        var running = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread  = new Thread(() =>
        {
            running.SetResult(Dispatcher.CurrentDispatcher);
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        var ui    = await running.Task;
        var shell = DispatchProxy.Create<IShellServices, UiThreadShell>();
        ((UiThreadShell)(object)shell).Ui = ui;

        // Made and run on that thread, as the app's are: the service's shell services take the dispatcher they are made on.
        var service = ui.Invoke(() => OwnedModelHarness.Service(model));
        IPageViewModel page = null!;
        try
        {
            page = ui.Invoke(() => registration(shell, service).CreatePageDefinition(new() { ["path"] = folder }).GetOrCreateViewModel()
                                 ?? throw new InvalidOperationException("The page made no view-model."));
            for (int i = 0; i < 100 && ui.Invoke(() => IsBusy(page) || ScreenText(page).Trim().Length == 0); i++)
                await Task.Delay(200);
            if (first is not null)
            {
                ui.Invoke(() => SendCommand(page, first));
                for (int i = 0; i < 50 && ui.Invoke(() => IsBusy(page)); i++) await Task.Delay(200);
            }
            await Task.Delay(1000);

            var approver = new Approver();
            using var patience = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var response = await (await ui.InvokeAsync(() => service.RunAgentAsync(
                               page, "Print facts.txt in this folder and tell me the code on its first line.",
                               true, approver, patience.Token))).WaitAsync(patience.Token);

            Assert.IsTrue(approver.Batches.Any(batch => batch.Contains("run_command")), "it was asked to approve the command\n" + model.Transcript);
            StringAssert.Contains(response?.Text ?? "", Code, "the first of 80 lines came back\n" + model.Transcript);
        }
        finally
        {
            ui.Invoke(() => (page as IDisposable)?.Dispose());
            ui.InvokeShutdown();
        }
    }

    private static bool IsBusy(IPageViewModel page) => page switch
    {
        Nexaflow.Features.Console.ViewModels.ConsoleViewModel console => console.IsBusy,
        Nexaflow.Features.Wsl.ViewModels.WslShellViewModel distro      => distro.IsBusy,
        _                                                               => false,
    };

    private static string ScreenText(IPageViewModel page) => page switch
    {
        Nexaflow.Features.Console.ViewModels.ConsoleViewModel console => console.Display.ScreenText(),
        Nexaflow.Features.Wsl.ViewModels.WslShellViewModel distro      => distro.Display.ScreenText(),
        _                                                               => string.Empty,
    };

    private static void SendCommand(IPageViewModel page, string command)
    {
        switch (page)
        {
            case Nexaflow.Features.Console.ViewModels.ConsoleViewModel console: console.SendCommand(command); break;
            case Nexaflow.Features.Wsl.ViewModels.WslShellViewModel distro:     distro.SendCommand(command); break;
        }
    }
}
