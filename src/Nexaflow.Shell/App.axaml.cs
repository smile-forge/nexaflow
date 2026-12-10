using Avalonia;
using Avalonia.Markup.Xaml;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Shell;

/// <summary>
/// The Avalonia application: its look (<c>App.axaml</c>) and its version. How long it runs and what it does are the shell's
/// (<see cref="Lifetime.ShellLifetime"/>, <see cref="Lifetime.ShellLaunch"/>), not the application's.
/// </summary>
public partial class App : Application
{
    /// <summary>The app's version: its assembly's, as the config files are stamped with it.</summary>
    public static string Version => (typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0, 0)).ToString();

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // Text is laid off the UI thread too — a page printed, a layout made in the background — and the theme answers only its own.
        AvaloniaStyles.FollowTheme(this);
    }
}
