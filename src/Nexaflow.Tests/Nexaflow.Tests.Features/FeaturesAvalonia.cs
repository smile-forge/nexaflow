using Avalonia;
using Avalonia.Headless;
using Avalonia.Media;

namespace Nexaflow.Tests.Features;

/// <summary>
/// Avalonia, for the features of this suite that read through it: the Solver asks whether a formula is finished with the same
/// reading the Avalonia text surface draws it from, made in Avalonia's text medium, whose faces need a platform to be found on. Started
/// once for the assembly (<see cref="FeaturesSuiteSetup"/>) as the app starts it: headless, with Skia for its fonts, and the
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

                  // Made here, as the app's first window makes it: Avalonia makes its font manager when it is first asked for and holds nobody off
                  // meanwhile, so two tests asking at once each make one, and the faces made known to the one let go of are found by no test after.
                  _ = FontManager.Current;
    }
}

/// <summary>The application the suite's Avalonia platform runs: nothing of its own, since nothing here is shown in a window.</summary>
public sealed class FeaturesAvaloniaApp : Application
{
}
