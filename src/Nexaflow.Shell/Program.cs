using Avalonia;

using Nexaflow.Shell.Lifetime;
using Nexaflow.Shell.Platform;

namespace Nexaflow.Shell;

/// <summary>The process's entry: Avalonia set up with no lifetime of its own, then run by the shell's, until its session ends.</summary>
internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        var lifetime = new ShellLifetime(args, PlatformServices.ForThisMachine());
        BuildAvaloniaApp().SetupWithoutStarting();
        return lifetime.Run();
    }

    /// <summary>The app as Avalonia builds it — also what the XAML previewer builds.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().LogToTrace();
}
