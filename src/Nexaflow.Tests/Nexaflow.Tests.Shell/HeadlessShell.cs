using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;

using Nexaflow.IO.Common.Cloud;
using Nexaflow.IO.Common.Shell;
using Nexaflow.IO.Native;
using Nexaflow.Localization;
using Nexaflow.Media.Audio;
using Nexaflow.Shell;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Tests.Shell;

/// <summary>
/// The one headless Avalonia session the assembly's tests run in, on the shell's own application — Fluent, the shell's styles, its
/// themes — started before the first test and ended after the last. It draws with Skia, not the headless stub, so a scene is
/// painted as the app paints it.
/// </summary>
[TestClass]
public static class HeadlessShell
{
    private static HeadlessUnitTestSession? _session;

    /// <summary>What this OS answers, made once as the app makes it: its speakers and codecs for the players under test.</summary>
    public static NativeSystem Native { get; private set; } = null!;

    /// <summary>Sound files opened as the app opens them.</summary>
    public static SoundFiles Songs => new(Native.SoundDecoder);

    [AssemblyInitialize]
    public static void Start(TestContext context)
    {
        // English from the source tree behind Str, so what a page or a dialog says is the sentence, not the bare key.
        Str.Source = new EnglishStrings(EnglishStringTable.Load());

        // What this OS answers, bound as the app binds it: a folder listed or an icon drawn reads it.
        Native = NativeSystem.ForThisMachine();
        Native.Bind();

        // One Avalonia for the assembly, as the app has one.
        _session = HeadlessUnitTestSession.StartNew(typeof(ShellTestApp), AvaloniaTestIsolationLevel.PerAssembly);
    }

    private sealed class EnglishStrings(IReadOnlyDictionary<string, string> strings) : ILocalizedStringSource
    {
        public string? Find(string key) => strings.GetValueOrDefault(key);
    }

    [AssemblyCleanup]
    public static void End() => _session?.Dispose();

    /// <summary>Runs <paramref name="test"/> on the session's UI thread and waits for it.</summary>
    public static void Run(Action test) => Session.Dispatch(test, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Runs <paramref name="test"/> on the session's UI thread and waits for it; the dispatcher keeps running while it awaits,
    /// so timers and posted work come due.</summary>
    public static void RunAsync(Func<Task> test) => Session.Dispatch(async () =>
    {
        await test();
        return true;
    }, CancellationToken.None).GetAwaiter().GetResult();

    /// <summary>Waits until the UI thread has run everything queued on it, down to its idlest work.</summary>
    public static void Settle() => Session.Dispatch(async () =>
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.SystemIdle);
        return true;
    }, CancellationToken.None).GetAwaiter().GetResult();

    private static HeadlessUnitTestSession Session => _session ?? throw new InvalidOperationException("the headless session has not started");
}

/// <summary>The shell's application as the session runs it: on the headless platform, drawn by Skia.</summary>
public static class ShellTestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        // Every window asks the caches the app hands it, as the app's do (ShellLaunch).
        .AfterSetup(_ => Application.Current!.Styles.Add(ShellPictures.OnEveryWindow(ShellFileIcons.Shared, ShellResourceIcons.Shared, ShellCloudStatuses.Shared)));
}
