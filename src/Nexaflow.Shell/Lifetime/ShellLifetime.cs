using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Threading;

using Nexaflow.Shell.Platform;
using Nexaflow.Shell.Windows;
using Nexaflow.Visuals.Avalonia.Automation;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using Nexaflow.Visuals.Avalonia.Common.Input;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Shell.Lifetime;

/// <summary>
/// How long the Nexaflow process runs. A shell, not a desktop app with a main window: windows come and go per workspace, a
/// <c>--prestart</c> launch runs resident with none, and an update keeps the process up until its installer starts — so the process
/// lives as long as its session, not its window count, and ends in one place (<see cref="OnSessionIdle"/>).
/// <para>
/// Avalonia is set up with no application lifetime of its own (<c>SetupWithoutStarting</c>) and this runs the UI thread's loop
/// itself (<see cref="Run"/>): Avalonia's lifetimes decide when an app ends from its windows, which is the one thing a shell must
/// not do. It also keeps the windows open, which tear-offs, pickers and printing are placed against.
/// </para>
/// </summary>
public sealed class ShellLifetime
{
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Window> _open = [];
    private int _exitCode;

    /// <param name="args">The command line the process was started with.</param>
    /// <param name="platform">What the operating system answers that Avalonia does not.</param>
    public ShellLifetime(string[] args, PlatformServices platform)
    {
        Args     = args;
        Platform = platform;
    }

    /// <summary>The lifetime of this process, once it runs; null before, and in the XAML previewer and tests that build views alone.</summary>
    public static ShellLifetime? Running { get; private set; }

    /// <summary>The command line the process was started with.</summary>
    public string[] Args { get; }

    /// <summary>What the operating system answers that Avalonia does not.</summary>
    public PlatformServices Platform { get; }

    /// <summary>True when the process runs resident (<c>--prestart</c>): it stays when its last window closes, so the next launch can
    /// show one at once.</summary>
    public bool IsResident { get; internal set; }

    /// <summary>
    /// True once an update's install has begun and the process is committed to ending so the installer can replace its files. The
    /// updater ends the process itself once the installer's script has started, so the last window closing does not: ending then
    /// would cut the updater short.
    /// </summary>
    public bool IsUpdating { get; internal set; }

    /// <summary>True once the run has been asked to end (<see cref="Shutdown"/>): the UI thread's loop stops when it next looks.</summary>
    public bool IsEnding => _stop.IsCancellationRequested;

    /// <summary>The shell windows open now, in the order they opened.</summary>
    public IReadOnlyList<NexaWindow> Windows => [.. _open.OfType<NexaWindow>()];

    /// <summary>The window in front, or else the one opened last; null while none is open.</summary>
    public Window? Foremost => _open.LastOrDefault(w => w.IsActive) ?? _open.LastOrDefault();

    /// <summary>The window a dialog asked for with no window of its own is modal over: <see cref="Foremost"/>. Throws when no window
    /// is open, since nothing could then have asked.</summary>
    public Window DialogOwner
        => Foremost ?? throw new InvalidOperationException("A dialog was asked for with no window open to show it over.");

    /// <summary>What runs the session; made as the loop starts.</summary>
    internal ShellLaunch? Launch { get; private set; }

    /// <summary>Runs the app: the session started, then the UI thread until <see cref="Shutdown"/>, then the session ended. Returns
    /// the exit code.</summary>
    public int Run()
    {
        Running = this;
        // Every control reads the wheel, motion and button settings from the system's answer, so it is in place before the first is built.
        SystemInput.Use(Platform.Input);
        if (Platform.ScreenSampling is { } sampling) ScreenEyedropper.Use(sampling);
        if (Platform.Pictures is { } pictures) SystemPictures.Use(pictures);
        // UI Automation is answered by Nexaflow's own bridge for every window and popup the app opens — the text a screen reader reads as a
        // document among what it answers, which Avalonia's own bridge has no pattern for.
        AutomationBridge.FollowEveryTopLevel();
        Window.WindowOpenedEvent.AddClassHandler(typeof(Window), OnWindowOpened, RoutingStrategies.Direct, handledEventsToo: true);
        Window.WindowClosedEvent.AddClassHandler(typeof(Window), OnWindowClosed, RoutingStrategies.Direct, handledEventsToo: true);
        // A tooltip only says what is under the pointer: its window lets the pointer through, so a press where one stands — a tab's ✕
        // under the tip of the ribbon button just used — reaches the control beneath.
        Control.LoadedEvent.AddClassHandler(typeof(ToolTip), OnToolTipShown, RoutingStrategies.Direct, handledEventsToo: true);

        Launch = new ShellLaunch(this);
        Launch.Start();

        if (!_stop.IsCancellationRequested) Dispatcher.UIThread.MainLoop(_stop.Token);

        Launch.End(_exitCode);
        return _exitCode;
    }

    /// <summary>Ends the UI thread's loop; <see cref="Run"/> then ends the session and returns <paramref name="exitCode"/>.</summary>
    public void Shutdown(int exitCode = 0)
    {
        _exitCode = exitCode;
        _stop.Cancel();
    }

    /// <summary>
    /// The session has no window left open. The app ends — unless it runs resident, or an update is ending it once its installer
    /// runs, which ending here would cut short.
    /// </summary>
    internal void OnSessionIdle()
    {
        if (!IsResident && !IsUpdating) Shutdown();
    }

    /// <summary>Reset Config: every setting wiped and the app started again, once the user has confirmed it.</summary>
    public void ResetAndRestart() => Launch?.ResetAndRestart();

    /// <summary>Closes every window open, each saving its state as it goes.</summary>
    internal void CloseAll()
    {
        foreach (var window in _open.ToList()) window.Close();
    }

    private void OnWindowOpened(object? sender, RoutedEventArgs e)
    {
        if (sender is Window window && !_open.Contains(window)) _open.Add(window);
    }

    private void OnWindowClosed(object? sender, RoutedEventArgs e)
    {
        if (sender is Window window) _open.Remove(window);
    }

    /// <summary>A tooltip shown in a window of its own lets the pointer through it; one drawn inside its owner's window has none to.</summary>
    private void OnToolTipShown(object? sender, RoutedEventArgs e)
    {
        if (sender is ToolTip tip && TopLevel.GetTopLevel(tip) is PopupRoot window) Platform.PointerPassThrough.LetThrough(window);
    }
}
