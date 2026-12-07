using Avalonia;
using Avalonia.Headless;

namespace Nexaflow.Tests.Features;

/// <summary>
/// Avalonia, for the features of this suite that read through it: the Solver asks whether a formula is finished with the same
/// reading the Avalonia text surface draws it from, made in Avalonia's text medium, whose faces need a platform to be found on. Started
/// once for the assembly (<see cref="FeaturesConfigIsolation"/>) as the app starts it: headless, with Skia for its fonts, and the
/// process's, so the solvers' background threads find it too.
/// </summary>
public static class FeaturesAvalonia
{
    /// <summary>Starts Avalonia for the process, unless something already has.</summary>
    public static void Start()
    {
        if (Application.Current is not null) return;
        AppBuilder.Configure<FeaturesAvaloniaApp>()
                  .UseSkia()
                  .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                  .SetupWithoutStarting();
    }
}

/// <summary>The application the suite's Avalonia platform runs: nothing of its own, since nothing here is shown in a window.</summary>
public sealed class FeaturesAvaloniaApp : Application
{
}
