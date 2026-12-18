using System.Diagnostics;
using System.Text.Json.Nodes;

using Avalonia.Media.Imaging;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Web.Dependencies;
using Nexaflow.Features.Web.Model;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Previews;

namespace Nexaflow.Features.Web.ViewModels;

/// <summary>
/// The Web tab as its view draws it: the address it was opened on worked out (<see cref="WebAddresses"/>), where the browser is
/// and what the page is called, whether it can step back or forward, the fallback when there is no browser, and the assistant's
/// view of the page — its context, and the tools that picture and scroll it through the <see cref="Live"/> page the view hands over.
/// </summary>
public partial class HtmlViewModel : ObservableObject, IPageViewModel, IContextPreview
{
    /// <summary>The longest edge of the screenshot the AI is handed: enough to read the page's text.</summary>
    private const double ToolCaptureEdge = 1200;

    private readonly IShellServices _shell;
    private readonly WebHistory? _history;
    private bool _resolved;

    /// <summary>The address the browser goes to first — <c>about:blank</c> until <see cref="Loaded"/> has worked it out.</summary>
    public Uri NavigationUri { get; private set; } = WebAddresses.Blank;

    /// <summary>The page's address worked out: a shortcut's target read, a file inside an archive extracted to a copy on this disk.
    /// Started by the constructor, because the file may be on a location, where reading it is a round trip; the view navigates once
    /// it completes.</summary>
    public Task Loaded { get; }

    /// <summary>Display name of what the tab was opened on.</summary>
    public string FileName { get; }

    /// <summary>The browser showing the page, once the view has one; null before then, and where the browser cannot run.</summary>
    public ILiveWebPage? Live { get; set; }

    [ObservableProperty] private string _currentUrl = string.Empty;
    [ObservableProperty] private bool   _isLoading  = true;

    /// <summary>The loaded document's title, or empty before it's known. Drives the tab title when present; otherwise the
    /// URL-derived form is used.</summary>
    [ObservableProperty] private string _pageTitle = string.Empty;

    /// <summary>A small picture of the page as it was last loaded, for the context preview; null until one is taken.</summary>
    [ObservableProperty] private Bitmap? _snapshot;

    /// <summary>False when the browser couldn't be started on this machine (e.g. the Edge WebView2 runtime is missing). The view
    /// swaps to a fallback panel that offers to open the page in the user's default browser instead.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WebViewVisible))]
    private bool _webViewAvailable = true;

    /// <summary>True while a shell-level modal overlay (AI response, Options, confirmation…) covers the page. The browser is a
    /// native window that draws over everything in the app's window, so it must hide to let the overlay show. Driven by the view
    /// through <see cref="IAirspaceContent"/>.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WebViewVisible))]
    private bool _isCovered;

    /// <summary>The browser is shown only when it's available AND not hidden behind a shell overlay.</summary>
    public bool WebViewVisible => WebViewAvailable && !IsCovered;

    /// <summary>Whether there is a page to go back to; Back is greyed out until there is.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoBackCommand))]
    private bool _canGoBack;

    /// <summary>Whether there is a page to go forward to; Forward is greyed out until there is.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoForwardCommand))]
    private bool _canGoForward;

    /// <summary>Human-readable reason the browser is unavailable; shown on the fallback panel.</summary>
    [ObservableProperty] private string _failureMessage = string.Empty;

    /// <summary>True when the failure is specifically a missing Edge WebView2 runtime — drives the "install the runtime" link on
    /// the fallback panel.</summary>
    [ObservableProperty] private bool _runtimeMissing;

    /// <summary>Raised when the URL or page title changes, so the tab title + breadcrumb can refresh.</summary>
    public event Action? PageChanged;

    /// <param name="filePath">What the tab was opened on: a web address, an HTML file or an Internet Shortcut.</param>
    /// <param name="files">The runtime's file system, which reads it.</param>
    /// <param name="shell">The runtime's shell.</param>
    /// <param name="history">The workspace's history: the pages gone to here are recorded in it, and the address bar offers them back. None,
    /// and nothing is recorded or offered.</param>
    /// <param name="config">The workspace's Web settings — where the address bar searches; the defaults when none.</param>
    /// <param name="opener">The window a page asked for that this tab is to be: its browser takes the request over rather than starting
    /// on an address.</param>
    public HtmlViewModel(string filePath, IVirtualFileSystem files, IShellServices shell, WebHistory? history = null,
                         WebConfig? config = null, IWebWindowRequest? opener = null)
    {
        FileName   = files.GetDisplayName(filePath);
        _shell     = shell;
        _history   = history;
        Opener     = opener;
        AddressBar = new WebAddressBar(config ?? new WebConfig(), history, address => Live?.Navigate(address));
        Loaded     = ResolveAsync(filePath, files);
    }

    /// <summary>The address bar: the page's address, and what is typed over it.</summary>
    public WebAddressBar AddressBar { get; }

    /// <summary>The window a page asked for that this tab is to be; null for a tab opened on an address.</summary>
    public IWebWindowRequest? Opener { get; }

    /// <summary>A page here asks for a window of its own: a Web tab is to be opened to take <see cref="IWebWindowRequest"/> over. With
    /// nothing listening the request is declined.</summary>
    public event Action<IWebWindowRequest>? WindowRequested;

    /// <summary>A page here that a script opened has closed its window: the tab is to close.</summary>
    public event Action? CloseRequested;

    /// <summary>A page here asks for a window of its own (<see cref="WindowRequested"/>).</summary>
    public void OpenWindow(IWebWindowRequest request)
    {
        if (WindowRequested is { } open) open(request);
        else request.Decline();
    }

    /// <summary>The page has closed its window (<see cref="CloseRequested"/>).</summary>
    public void ReportWindowClosing() => CloseRequested?.Invoke();

    partial void OnCurrentUrlChanged(string value) => AddressBar.Show(value);

    private async Task ResolveAsync(string filePath, IVirtualFileSystem files)
    {
        try
        {
            NavigationUri = await WebAddresses.ResolveAsync(filePath, files);
            CurrentUrl    = NavigationUri.ToString();
        }
        finally
        {
            _resolved = true;
            OnPropertyChanged(nameof(IsContextReady));
        }
    }

    // ── The browser ──────────────────────────────────────────────────────

    /// <summary>Takes the browser to <paramref name="url"/> (used by breadcrumb crumbs).</summary>
    public void NavigateTo(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var address)) Live?.Navigate(address);
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void GoBack() => Live?.GoBack();

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void GoForward() => Live?.GoForward();

    [RelayCommand]
    private void Reload() => Live?.Reload();

    /// <summary>The browser has set off for <paramref name="url"/>. The old title no longer applies; the URL form shows until
    /// the new title arrives.</summary>
    public void ReportNavigationStarting(string url)
    {
        IsLoading  = true;
        CurrentUrl = url;
        PageTitle  = string.Empty;
        PageChanged?.Invoke();
    }

    /// <summary>The browser has arrived at <paramref name="url"/>, whose document is titled <paramref name="title"/> — and, when it
    /// <paramref name="succeeded"/>, recorded in the workspace's history.</summary>
    public void ReportNavigationCompleted(string url, string title, bool succeeded = true)
    {
        IsLoading  = false;
        CurrentUrl = url;
        PageTitle  = title;
        PageChanged?.Invoke();

        if (succeeded && _history is { } history && Uri.TryCreate(url, UriKind.Absolute, out var address))
            _ = history.RecordVisitAsync(address, title);
    }

    /// <summary>The document has retitled itself.</summary>
    public void ReportDocumentTitle(string title)
    {
        PageTitle = title;
        PageChanged?.Invoke();

        if (_history is { } history && Uri.TryCreate(CurrentUrl, UriKind.Absolute, out var address))
            _ = history.RetitleAsync(address, title);
    }

    /// <summary>The browser's history has changed: where it can now step to.</summary>
    public void ReportHistory(bool canGoBack, bool canGoForward)
    {
        CanGoBack    = canGoBack;
        CanGoForward = canGoForward;
    }

    /// <summary>
    /// The browser cannot run on this machine: the page swaps to its fallback panel and offers to open the page in the user's
    /// default browser instead.
    /// </summary>
    public void ReportBrowserUnavailable(bool runtimeMissing, string message)
    {
        IsLoading        = false;
        WebViewAvailable = false;
        RuntimeMissing   = runtimeMissing;
        FailureMessage   = message;
        PageChanged?.Invoke();

        // No browser to be the window a page asked for: the page that asked is told it has none.
        Opener?.Decline();

        // Proactively offer to open it externally; the in-tab panel stays as a fallback if they decline.
        if (WebAddresses.CanHandOver(NavigationUri))
            _shell.ShowConfirmation(
                Str.Get("Web.Fallback.UnavailableTitle"),
                Str.Format("Web.Fallback.UnavailableFormat", FailureMessage),
                onConfirm: OpenInDefaultBrowser,
                onCancel: static () => { });
    }

    /// <summary>Opens the page in the user's default browser, when its address is one the OS shell may be handed.</summary>
    [RelayCommand]
    private void OpenInDefaultBrowser()
    {
        if (!WebAddresses.CanHandOver(NavigationUri))
        {
            _shell.ShowError("This page can't be opened in an external browser.");
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(NavigationUri.ToString()) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _shell.ShowError(Str.Format("Web.Error.OpenBrowserFormat", ex.Message));
        }
    }

    /// <summary>Opens the WebView2 runtime's download page in the user's default browser.</summary>
    [RelayCommand]
    private void OpenRuntimeDownload()
    {
        try { Process.Start(new ProcessStartInfo(WebView2Dependency.DownloadPage) { UseShellExecute = true }); }
        catch (Exception ex) { _shell.ShowError(Str.Format("Web.Error.OpenDownloadPageFormat", ex.Message)); }
    }

    // ── IContextPreview ───────────────────────────────────────────────────

    /// <summary>
    /// A reminder of the page for the conversation context panel: its <see cref="Snapshot"/> and address — what the
    /// conversation is about, not a second browser (the live one cannot be shown twice). The panel's header gives its
    /// title. A fresh model each time the chip is selected, per the contract; its view binds to the snapshot but owns none
    /// of it.
    /// </summary>
    public object CreateContextPreview() => new PagePreview<HtmlViewModel>(this);

    /// <summary>
    /// Takes <see cref="Snapshot"/> of the page as it now stands. Called by the view once a page has loaded; a
    /// capture that comes back empty, or is cancelled by the next navigation, leaves the last snapshot standing.
    /// </summary>
    public async Task TakeSnapshotAsync(CancellationToken ct)
    {
        if (!WebViewAvailable || Live is not { } live) return;

        var png = await live.CapturePngAsync(PageSnapshot.MaxEdge, ct);
        if (ct.IsCancellationRequested || png is not { Length: > 0 }) return;

        Snapshot = PageSnapshot.Decode(png);
    }

    // ── IPageViewModel ────────────────────────────────────────────────────

    /// <summary>False until the address the tab was opened on is worked out — or found unworkable — so the model is never told of a page with none.</summary>
    public bool IsContextReady => _resolved;

    public string GetContext()
    {
        var loading = IsLoading ? " (loading)" : string.Empty;
        var title   = string.IsNullOrWhiteSpace(PageTitle) ? string.Empty : $" titled \"{PageTitle}\"";
        return $"Web view: '{CurrentUrl}'{title}{loading}.";
    }

    /// <summary>
    /// The security/trust boundary these tools act within is the page itself: its current URL. Distinct per
    /// page and updated on navigation (a new page is a genuinely new boundary), so two web tabs pinned into one
    /// AI conversation stay distinguishable in the hub instead of collapsing first-wins (aspect 4). Falls back
    /// to the initial navigation target on the off chance the live URL hasn't been reported yet.
    /// </summary>
    public string? GetSecurityContext()
        => string.IsNullOrWhiteSpace(CurrentUrl) ? NavigationUri.ToString() : CurrentUrl;

    /// <summary>
    /// Tells the model up front that the URL and title alone don't convey the page — it has to look, using the
    /// two visual tools this page exposes.
    /// </summary>
    public string? GetAiSystemPromptGuidance()
        => "You can't read this web page from its URL and title alone. Call capture_web_page to see what's "
         + "actually rendered, and scroll_web_page to walk through a page taller than the viewport.";

    /// <summary>
    /// Tools the AI can call to <em>see</em> the page (the URL and title alone don't convey the content):
    /// capture the current view, and scroll up/down to read a page taller than the viewport. Both are
    /// read-only (no approval prompt); each returns a screenshot plus how much of the page is visible.
    /// </summary>
    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new DelegateClientTool(
            "capture_web_page",
            "Capture a screenshot of the part of the page currently visible in this web view so you can " +
            "see what's actually rendered (text, layout, images). The result also tells you how much of " +
            "the whole page this view covers. Call it when the user asks about the page's content or appearance.",
            [],
            ToolSafety.SafeOperation,
            (_, ct) => BuildCaptureResultAsync(ct),
            parallelizable: false) { Needs = [AiAbility.ImageRecognition] },

        new DelegateClientTool(
            "scroll_web_page",
            "Scroll the web view by about three quarters of its height, then return a fresh screenshot. " +
            "Use this to read a page taller than the viewport — scroll \"down\" repeatedly to walk to the " +
            "bottom (the result says when you've reached it), or \"up\" to go back.",
            [new ClientToolParameter("direction", "Which way to scroll: \"down\" (default) or \"up\".", Required: false)],
            ToolSafety.SafeOperation,
            ScrollWebPageToolAsync,
            parallelizable: false,
            exemptFromRepeatGuard: true),   // repeated "scroll down" is real progress, not spinning
    ];

    private async Task<ToolResult> ScrollWebPageToolAsync(JsonObject args, CancellationToken ct)
    {
        if (!WebViewAvailable || Live is not { } live)
            return ToolResult.Error("The web page can't be scrolled right now.");

        var up = string.Equals(args["direction"]?.GetValue<string>()?.Trim(), "up", StringComparison.OrdinalIgnoreCase);
        await live.ScrollByViewportFractionAsync(up ? -0.75 : 0.75, ct);
        return await BuildCaptureResultAsync(ct);
    }

    /// <summary>Captures the current view and reports how much of the page it covers, as one tool result.</summary>
    private async Task<ToolResult> BuildCaptureResultAsync(CancellationToken ct)
    {
        if (!WebViewAvailable || Live is not { } live)
            return ToolResult.Error("The web page can't be captured right now.");

        var png = await live.CapturePngAsync(ToolCaptureEdge, ct);
        if (png is not { Length: > 0 })
            return ToolResult.Error("Couldn't capture the page image.");

        var metrics = (await live.ReadScrollAsync(ct))?.Describe() ?? string.Empty;
        var text    = "A screenshot of the current web view is attached for you to look at."
                    + (metrics.Length > 0 ? " " + metrics : string.Empty);

        return ToolResult.Ok($"Captured the page ({CurrentUrl}).", text)
            with { Images = [new ContextImage(png, "image/png", CurrentUrl)] };
    }
}
