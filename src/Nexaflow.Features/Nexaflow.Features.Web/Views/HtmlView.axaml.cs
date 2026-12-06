using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

using Nexaflow.Features.Common;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Web.Views;

/// <summary>
/// Draws a <see cref="HtmlViewModel"/>: the Web tab. What it holds here is the browser — started once the page's address is
/// worked out, handed to the view-model as its live page, its reports passed on — and keeping that browser, page and history,
/// while the tab is off screen.
/// </summary>
[ViewFor(typeof(HtmlViewModel))]
public partial class HtmlView : UserControl, IAirspaceContent, IDisposable
{
    private readonly BrowserPage? _browser;
    private CancellationTokenSource? _snapshotCts;
    private IAsyncDisposable? _held;
    private bool _started;
    private bool _disposed;

    public HtmlView() => InitializeComponent();

    public HtmlView(HtmlViewModel model) : this()
    {
        DataContext = model;

        _browser = new BrowserPage(Browser);
        _browser.NavigationStarting  += url =>
        {
            CancelSnapshot();
            model.ReportNavigationStarting(url);
        };
        _browser.NavigationCompleted += url =>
        {
            model.ReportNavigationCompleted(url, _browser.DocumentTitle);
            TakeSnapshot(model);
        };
        _browser.TitleChanged   += model.ReportDocumentTitle;
        _browser.HistoryChanged += model.ReportHistory;
        _browser.Unavailable    += reason => model.ReportBrowserUnavailable(reason.RuntimeMissing, reason.Message);
        model.Live = _browser;
    }

    private HtmlViewModel? Model => DataContext as HtmlViewModel;

    /// <summary>
    /// Shown: the first time, the browser is started on the page's address — or the fallback shown, on a machine without the
    /// runtime; back from another tab or another window, the browser held while it was away is let go into its new place.
    /// </summary>
    protected override async void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);

        if (_held is { } held)
        {
            _held = null;
            await held.DisposeAsync();
            return;
        }

        if (_started || _browser is null || Model is not { WebViewAvailable: true } model) return;
        _started = true;

        if (BrowserAvailability.BeforeStart(WebViewAdapterInfo.GetAdapterInfo(WebViewAdapterType.WebView2)) is { } missing)
        {
            model.ReportBrowserUnavailable(missing.RuntimeMissing, missing.Message);
            return;
        }

        await model.Loaded;
        if (!_disposed) _browser.Start(model.NavigationUri);
    }

    /// <summary>
    /// Leaving the window — the tab switched away from, or carried to another window. Avalonia ends a native control's browser
    /// once it has left; held, it keeps its page, its history and where it was scrolled to, until the view is shown again.
    /// </summary>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (!_disposed && _started && Model is { WebViewAvailable: true }) _held ??= Browser.BeginReparentingAsync();
    }

    /// <summary>Pictures the page just loaded for the context preview. The next navigation cancels it, so a slow capture of the
    /// old page never lands over the new one.</summary>
    private async void TakeSnapshot(HtmlViewModel model)
    {
        CancelSnapshot();
        var cts = _snapshotCts = new CancellationTokenSource();
        try { await model.TakeSnapshotAsync(cts.Token); }
        catch (OperationCanceledException) { /* a newer page, or the tab closed */ }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException)
        {
            // The browser went away mid-capture; the last snapshot stands.
        }
    }

    private void CancelSnapshot()
    {
        _snapshotCts?.Cancel();
        _snapshotCts?.Dispose();
        _snapshotCts = null;
    }

    /// <summary>
    /// Hides the browser while a shell overlay covers the page, and shows it after: it is a native window, drawn over everything
    /// in the app's window, so the overlay could not show otherwise.
    /// </summary>
    void IAirspaceContent.SetCoveredByOverlay(bool covered)
    {
        if (Model is { } model) model.IsCovered = covered;
    }

    /// <summary>Ends the tab's browser when the tab closes: let go of where it was held off screen, or taken out of the window.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        CancelSnapshot();
        if (Model is { } model && ReferenceEquals(model.Live, _browser)) model.Live = null;
        _browser?.Dispose();

        if (_held is { } held)
        {
            _held = null;
            _ = held.DisposeAsync().AsTask();
        }
        else if (Browser.Parent is Panel panel)
        {
            panel.Children.Remove(Browser);
        }
        GC.SuppressFinalize(this);
    }
}
