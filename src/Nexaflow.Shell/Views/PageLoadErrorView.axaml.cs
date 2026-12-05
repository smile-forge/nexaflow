using Avalonia.Controls;
using Avalonia.Interactivity;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Dependencies;
using Nexaflow.Interaction;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Dropping;

namespace Nexaflow.Shell.Views;

/// <summary>
/// What a tab shows when its feature's view could not be made. The failure stays with the tab that owns it rather than reaching the
/// app's last-resort handler, which can only say something went wrong: the exception is selectable and copyable, and any missing
/// third-party component is named as the likely reason.
/// </summary>
public partial class PageLoadErrorView : UserControl
{
    private readonly string _details;
    private readonly Action _showComponents;

    /// <summary>For the XAML previewer, which constructs a view without a session.</summary>
    public PageLoadErrorView() : this(null, null, null!, () => { }, string.Empty) { }

    /// <param name="page">The page that failed, for its title and kind; null when there is none to name.</param>
    /// <param name="error">The exception the content factory threw.</param>
    /// <param name="dependencies">The session's components, any missing one of which is named as the likely cause.</param>
    /// <param name="showComponents">Opens the About page, which lists every component, in a window open on the session.</param>
    /// <param name="logPath">The crash log the failure was recorded in.</param>
    public PageLoadErrorView(Page? page, Exception? error, ExternalDependencyRegistry dependencies, Action showComponents, string logPath)
    {
        _showComponents = showComponents;
        InitializeComponent();

        var what = Describe(page);
        HeadlineText.Text = what is null ? Str.Get("Shell.PageError.Headline") : Str.Format("Shell.PageError.HeadlineFormat", what);

        _details         = BuildDetails(page, error);
        DetailText.Text  = _details;
        LogPathText.Text = Str.Format("Shell.PageError.LogPathFormat", logPath);

        if (dependencies is not null) ShowLikelyCauses(dependencies);
    }

    private static string? Describe(Page? page)
        => page is null                              ? null
         : !string.IsNullOrWhiteSpace(page.Title)    ? page.Title
         : !string.IsNullOrWhiteSpace(page.PageKind) ? page.PageKind
         : null;

    private static string BuildDetails(Page? page, Exception? error)
    {
        var lines = new List<string>();
        if (page?.PageKind is { Length: > 0 } kind) lines.Add($"Page kind: {kind}");
        if (page?.Title is { Length: > 0 } title)   lines.Add($"Title: {title}");
        lines.Add(error?.ToString() ?? "No exception was recorded.");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Names any required component the last probe could not find: a correlation rather than a diagnosis — hence "probably", and
    /// nothing at all when everything is present. A missing native runtime is by far the commonest way a view's constructor throws.
    /// </summary>
    private void ShowLikelyCauses(ExternalDependencyRegistry dependencies)
    {
        var blocking = dependencies.Reports.Where(r => r.IsBlocking).ToList();
        if (blocking.Count == 0) return;

        DependencyList.ItemsSource = blocking;
        DependencyPanel.IsVisible  = true;
    }

    /// <summary>Copies the detail; the clipboard may be held by another process, which is not worth a second error.</summary>
    private void OnCopyClick(object? sender, RoutedEventArgs e) => _ = ClipboardRouter.Write(this, ComposedPayload.OfText(_details));

    private void OnComponentsClick(object? sender, RoutedEventArgs e) => _showComponents();
}
