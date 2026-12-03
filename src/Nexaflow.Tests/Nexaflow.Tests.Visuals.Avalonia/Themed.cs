using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Themes.Simple;
using Avalonia.Threading;

namespace Nexaflow.Tests.Visuals.Avalonia;

/// <summary>
/// A window that gives the controls in it the templates a real theme does — a list its rows and scroller, a tree its
/// items, a text box its editor — for a test of something that only exists once those parts do. The theme is the
/// window's own, so nothing else the session draws changes. Avalonia.Common's own templated controls get theirs too, from the dictionary an app merges.
/// </summary>
internal static class Themed
{
    private static readonly Uri Generic = new("avares://Nexaflow.Visuals.Avalonia.Common/Themes/Generic.axaml");

    /// <summary>Avalonia.Common's control themes, as an app merges them.</summary>
    public static IResourceProvider CommonThemes() => (IResourceProvider)AvaloniaXamlLoader.Load(Generic);
    public static Window Window(Control content, double width = 400, double height = 400)
    {
        // The theme before the content: a control looks its theme up as it joins the window, and keeps what it found.
        var window = new Window { Width = width, Height = height };
        window.Styles.Add(new SimpleTheme());
        window.Resources.MergedDictionaries.Add(CommonThemes());
        window.Content = content;
        return window;
    }

    /// <summary>Shows <paramref name="content"/> in a themed window, runs <paramref name="body"/>, and closes it.</summary>
    public static void Showing(Control content, Action<Window> body, double width = 400, double height = 400)
    {
        var window = Window(content, width, height);
        window.Show();
        Settle(window);
        try
        {
            body(window);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Lays <paramref name="window"/> out and runs what that queued — the rows a list makes, a scroll it
    /// reports — so a test reads the window as a reader would next see it.</summary>
    public static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
