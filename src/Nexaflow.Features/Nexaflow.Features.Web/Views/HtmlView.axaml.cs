using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;

using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Features.Common;
using Nexaflow.Features.Web.ViewModels;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Features.Web.Views;

/// <summary>
/// Draws a <see cref="HtmlViewModel"/>: the Web tab. What it holds here is the browser — started once the page's address is worked
/// out, or taken over as the window a page asked for, handed to the view-model as its live page, its reports passed on — and
/// keeping that browser, page and history, while the tab is off screen; and the keys of the address bar, which Ctrl+L, Alt+D and F6
/// put the caret in, from the page as from anywhere else in the tab.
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
        _browser.NavigationCompleted += (url, succeeded) =>
        {
            model.ReportNavigationCompleted(url, _browser.DocumentTitle, succeeded);
            TakeSnapshot(model);
        };
        _browser.TitleChanged     += model.ReportDocumentTitle;
        _browser.HistoryChanged   += model.ReportHistory;
        _browser.Unavailable      += reason => model.ReportBrowserUnavailable(reason.RuntimeMissing, reason.Message);
        _browser.WindowRequested  += model.OpenWindow;
        _browser.WindowClosing    += model.ReportWindowClosing;
        _browser.AddressRequested += FocusAddress;
        model.Live = _browser;

        AddressBox.GotFocus  += OnAddressGotFocus;
        AddressBox.LostFocus += OnAddressLostFocus;
        AddressBox.AddHandler(KeyDownEvent, OnAddressKeyDown, RoutingStrategies.Tunnel);
        SuggestionList.Tapped += OnSuggestionTapped;
    }

    private HtmlViewModel? Model => DataContext as HtmlViewModel;

    /// <summary>
    /// Shown: the first time, the browser is started on the page's address — or made to be the window a page asked for, or the
    /// fallback shown, on a machine without the runtime; back from another tab or another window, the browser held while it was away
    /// is let go into its new place.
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
        if (_disposed) return;

        if (model.Opener is NewWebWindow window) _browser.Adopt(window);
        else _browser.Start(model.NavigationUri);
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

    /// <summary>Ctrl+L, Alt+D or F6 anywhere in the tab outside the page — the page's own are heard by the browser.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (IsAddressKey(e))
        {
            FocusAddress();
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    private static bool IsAddressKey(KeyEventArgs e)
        => (e.Key == Key.L && e.KeyModifiers == KeyModifiers.Control)
        || (e.Key == Key.D && e.KeyModifiers == KeyModifiers.Alt)
        || (e.Key == Key.F6 && e.KeyModifiers == KeyModifiers.None);

    /// <summary>Puts the caret in the address bar, its text chosen — as Ctrl+L does in a browser.</summary>
    private void FocusAddress()
    {
        AddressBox.Focus(NavigationMethod.Tab);
        Model?.AddressBar.BeginEditing();
        AddressBox.SelectAll();
    }

    /// <summary>Typing begins. The whole address is chosen, so what is typed replaces it — after a click has put the caret where it
    /// landed, which it does once the focus has arrived.</summary>
    private void OnAddressGotFocus(object? sender, FocusChangedEventArgs e)
    {
        Model?.AddressBar.BeginEditing();
        Dispatcher.UIThread.Post(AddressBox.SelectAll, DispatcherPriority.Input);
    }

    /// <summary>Leaving the bar puts the page's address back — unless what took the pointer is the list under it.</summary>
    private void OnAddressLostFocus(object? sender, RoutedEventArgs e)
    {
        if (SuggestionPanel.IsPointerOver) return;
        if (Model?.AddressBar is { IsEditing: true } bar) bar.Cancel();
    }

    /// <summary>Enter goes, Escape gives up — both handing the focus back to the page — Up and Down choose, Shift+Delete takes the page
    /// chosen out of the history.</summary>
    private void OnAddressKeyDown(object? sender, KeyEventArgs e)
    {
        if (Model?.AddressBar is not { } bar) return;

        switch (e.Key)
        {
            case Key.Enter:
                bar.Commit();
                Browser.Focus();
                e.Handled = true;
                break;
            case Key.Escape:
                bar.Cancel();
                Browser.Focus();
                e.Handled = true;
                break;
            case Key.Down when bar.IsOffering:
                bar.MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up when bar.IsOffering:
                bar.MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.Delete when e.KeyModifiers == KeyModifiers.Shift && bar.Selected is { IsVisited: true } chosen:
                bar.RemoveSuggestion(chosen);
                e.Handled = true;
                break;
        }
    }

    /// <summary>A click on a suggestion goes there — not one on its button, which takes the page out of the history.</summary>
    private void OnSuggestionTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (Model?.AddressBar is not { } bar || SuggestionList.SelectedItem is not WebSuggestion) return;

        bar.Commit();
        Browser.Focus();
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
