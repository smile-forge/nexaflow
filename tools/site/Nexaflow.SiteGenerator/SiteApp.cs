using Avalonia;
using Avalonia.Headless;

namespace Nexaflow.SiteGenerator;

/// <summary>
/// The Avalonia a page is laid out in: nothing is shown, but faces are read and pictures painted with Skia, as the app reads and paints
/// them. Started once, on the thread that then writes the site, which so becomes the thread Avalonia's own objects belong to.
/// </summary>
internal sealed class SiteApp : Application
{
    public static void Start() => AppBuilder.Configure<SiteApp>()
        .UseSkia()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
        .SetupWithoutStarting();
}
