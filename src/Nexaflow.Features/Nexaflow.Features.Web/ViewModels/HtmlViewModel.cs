using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Nodes;

using Avalonia.Media.Imaging;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Web.Dependencies;
using Nexaflow.Features.Web.Model;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Previews;
using Nexaflow.Visuals.Avalonia.Common.Theming;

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
    private readonly WebZoomLevels? _zoomLevels;
    private readonly WebConfig _config;
    private bool _zoomFromBrowser;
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
    public ILiveWebPage? Live
    {
        get => _live;
        set
        {
            _live = value;
            ApplySound();
        }
    }

    private ILiveWebPage? _live;

    /// <summary>The site's own icon, as PNG bytes, which the tab shows; null where it has none.</summary>
    [ObservableProperty] private byte[]? _siteIcon;

    /// <summary>The page is playing sound — heard, or held back.</summary>
    [ObservableProperty] private bool _isPlayingSound;

    /// <summary>The person let the page be heard. A page starts held back; let be, it is heard only while its tab is in front.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAudible), nameof(SoundLabel))]
    private bool _soundAllowed;

    /// <summary>The tab is the one in front in its pane.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAudible))]
    private bool _isInFront;

    /// <summary>Whether the page's sound is heard now: let be, and its tab in front.</summary>
    public bool IsAudible => SoundAllowed && IsInFront;

    /// <summary>What the sound button does, pressed: its tooltip and its name.</summary>
    public string SoundLabel => Str.Get(SoundAllowed ? "Web.Sound.Mute" : "Web.Sound.Unmute");

    partial void OnSoundAllowedChanged(bool value) => ApplySound();

    partial void OnIsInFrontChanged(bool value) => ApplySound();

    /// <summary>The browser holds the sound back unless the page is to be heard.</summary>
    private void ApplySound() => Live?.SetMuted(!IsAudible);

    /// <summary>Lets the page be heard — while its tab is in front — or holds it back again.</summary>
    [RelayCommand]
    private void ToggleSound() => SoundAllowed = !SoundAllowed;

    /// <summary>A link to open in a tab behind this one — one Ctrl+clicked in the page.</summary>
    public event Action<Uri>? BackgroundTabRequested;

    /// <summary>Opens <paramref name="address"/> in a tab behind this one, which stays in front.</summary>
    public void OpenInBackground(Uri address) => BackgroundTabRequested?.Invoke(address);

    /// <summary>Whether the browser offers to save the passwords typed into pages, and fills them in again: the workspace's setting.</summary>
    public bool SavesPasswords => _config.SavePasswords;

    /// <summary>The site shows a new icon.</summary>
    public void ReportSiteIcon(byte[]? picture) => SiteIcon = picture;

    /// <summary>The page began or stopped playing sound.</summary>
    public void ReportPlayingSound(bool playing) => IsPlayingSound = playing;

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

    /// <summary>The browser is shown when it's available, not hidden behind a shell overlay, and no panel stands in for the page — a
    /// certificate that failed, or the page having stopped working.</summary>
    public bool WebViewVisible => WebViewAvailable && !IsCovered && CertificateProblem is null && !IsCrashed;

    /// <summary>How safely the page showing came: what the padlock in the address bar says.</summary>
    [ObservableProperty] private WebConnection _connection = WebConnection.Local;

    /// <summary>A page stopped because its site's certificate failed: the panel saying so stands in for the page until it is left.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WebViewVisible), nameof(HasCertificateProblem), nameof(CertificateHeading), nameof(CertificateReason))]
    private CertificateProblem? _certificateProblem;

    public bool HasCertificateProblem => CertificateProblem is not null;

    /// <summary>The certificate panel's heading; empty with no problem to show.</summary>
    public string CertificateHeading => CertificateProblem?.Heading ?? string.Empty;

    /// <summary>Why the certificate failed; empty with no problem to show.</summary>
    public string CertificateReason => CertificateProblem?.Reason ?? string.Empty;

    /// <summary>The page stopped working: the panel saying so stands in for it until it is reloaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WebViewVisible))]
    private bool _isCrashed;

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
    /// <param name="zoomLevels">The zoom each site is read at in the workspace: a site's is put back as it is gone to, and kept as it
    /// is changed. None, and every page starts at 100%.</param>
    /// <param name="downloads">The workspace's downloads, which a download begun here joins. None, and the browser handles it.</param>
    public HtmlViewModel(string filePath, IVirtualFileSystem files, IShellServices shell, WebHistory? history = null,
                         WebConfig? config = null, IWebWindowRequest? opener = null, WebZoomLevels? zoomLevels = null,
                         WebDownloads? downloads = null)
    {
        FileName    = files.GetDisplayName(filePath);
        _shell      = shell;
        _history    = history;
        _zoomLevels = zoomLevels;
        _config     = config ?? new WebConfig();
        Opener      = opener;
        Downloads   = downloads;
        AddressBar  = new WebAddressBar(_config, history, address => Live?.Navigate(address));
        FindBar     = new WebFindBar(() => Live);
        Zoom.PropertyChanged += OnZoomChanged;
        Loaded      = ResolveAsync(filePath, files);
    }

    /// <summary>Find on page: Ctrl+F's bar.</summary>
    public WebFindBar FindBar { get; }

    /// <summary>How large the page is drawn: the zoom chip's, the browser's own Ctrl+wheel and Ctrl+plus, and the site's as last set.</summary>
    public TextZoom Zoom { get; } = new();

    /// <summary>The workspace's downloads; null where this tab keeps none.</summary>
    public WebDownloads? Downloads { get; }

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

    partial void OnCurrentUrlChanged(string value)
    {
        AddressBar.Show(value);
        PinToRibbonCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The page showing, as an address; null before there is one.</summary>
    private Uri? ShownAddress => Uri.TryCreate(CurrentUrl, UriKind.Absolute, out var address) ? address : null;

    /// <summary>Pins the page showing to the ribbon, as dragging its link there does: a button that opens it in a Web tab.</summary>
    [RelayCommand(CanExecute = nameof(CanPin))]
    private void PinToRibbon()
    {
        if (ShownAddress is not { } address || !CanPin()) return;
        _shell.PinToRibbon(DragKinds.Link, address.AbsoluteUri);
        _shell.ShowNotification(Str.Format("Web.Pin.Pinned", address.Host));
    }

    /// <summary>A web page can be pinned; a file or the browser's blank page cannot.</summary>
    private bool CanPin() => ShownAddress is { Scheme: "http" or "https" };

    /// <summary>Opens the browser's print preview — printing, or saving the page as a PDF.</summary>
    [RelayCommand]
    private void Print() => Live?.Print();

    /// <summary>Leaves a page whose certificate failed: the panel goes, and the browser goes back to the page it came from.</summary>
    [RelayCommand]
    private void LeaveSite()
    {
        if (CertificateProblem is not { } problem) return;
        CertificateProblem = null;
        if (!string.Equals(ShownAddress?.Host, problem.Address.Host, StringComparison.OrdinalIgnoreCase)) return;

        if (CanGoBack) Live?.GoBack();
        else Live?.Navigate(_config.HomePageAddress());
    }

    /// <summary>Goes on to a site whose certificate failed: the browser lets it past for as long as it runs, and the padlock says so.</summary>
    [RelayCommand]
    private void ContinueToSite()
    {
        if (CertificateProblem is not { } problem) return;
        CertificateProblem = null;
        Live?.ProceedPast(problem.Address);
    }

    /// <summary>Loads again a page that stopped working.</summary>
    [RelayCommand]
    private void ReloadCrashed()
    {
        IsCrashed = false;
        Live?.Reload();
    }

    /// <summary>The browser has zoomed the page — from inside it, with Ctrl+wheel or Ctrl+plus — to <paramref name="factor"/>.</summary>
    public void ReportZoom(double factor)
    {
        _zoomFromBrowser = true;
        try { Zoom.Percent = Math.Clamp((int)Math.Round(factor * 100), TextZoom.MinPercent, TextZoom.MaxPercent); }
        finally { _zoomFromBrowser = false; }
        _zoomLevels?.Remember(ShownAddress, Zoom.Percent);
    }

    /// <summary>The zoom was set here — the zoom chip, or a site's put back: the browser is told, and the site's zoom kept.</summary>
    private void OnZoomChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(TextZoom.Percent) || _zoomFromBrowser) return;
        Live?.SetZoom(Zoom.Percent / 100.0);
        _zoomLevels?.Remember(ShownAddress, Zoom.Percent);
    }

    /// <summary>The browser says how safely the page showing came.</summary>
    public void ReportConnection(WebConnection connection) => Connection = connection;

    /// <summary>A page was stopped before it showed: its site's certificate failed.</summary>
    public void ReportCertificateProblem(CertificateProblem problem)
    {
        IsLoading          = false;
        CertificateProblem = problem;
    }

    /// <summary>The page stopped working.</summary>
    public void ReportCrash()
    {
        IsLoading = false;
        IsCrashed = true;
    }

    /// <summary>A page here has begun a download: it joins the workspace's, or is dropped where this tab keeps none.</summary>
    public void StartDownload(IWebDownloadRequest request)
    {
        if (Downloads is { } downloads) _ = downloads.StartAsync(request);
        else request.Decline();
    }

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

    /// <summary>The browser has set off for <paramref name="url"/>. The old title, what was found and any panel standing in for the
    /// page no longer apply; the URL form shows until the new title arrives, and the padlock says what the address alone says.</summary>
    public void ReportNavigationStarting(string url)
    {
        IsLoading          = true;
        CurrentUrl         = url;
        PageTitle          = string.Empty;
        CertificateProblem = null;
        IsCrashed          = false;
        Connection         = WebConnection.ForAddress(ShownAddress);
        FindBar.PageChanged();
        PageChanged?.Invoke();

        // The site's zoom, as it was last set: a browser reads a site at one size on every page of it.
        if (_zoomLevels is { } levels) Zoom.Percent = Math.Clamp(levels.For(ShownAddress), TextZoom.MinPercent, TextZoom.MaxPercent);
    }

    /// <summary>
    /// The page's address is now <paramref name="url"/> without a new page starting — a site moving within one page, or a redirect
    /// landing: the address bar, the tab's title and its breadcrumb follow it. The same address again changes nothing.
    /// </summary>
    public void ReportAddress(string url)
    {
        if (string.IsNullOrEmpty(url) || url == CurrentUrl) return;
        CurrentUrl = url;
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
            parallelizable: false) { Needs = [AiAbility.ImageRecognition], OnScreenOnly = true },

        new DelegateClientTool(
            "scroll_web_page",
            "Scroll the web view by about three quarters of its height, then return a fresh screenshot. " +
            "Use this to read a page taller than the viewport — scroll \"down\" repeatedly to walk to the " +
            "bottom (the result says when you've reached it), or \"up\" to go back.",
            [new ClientToolParameter("direction", "Which way to scroll: \"down\" (default) or \"up\".", Required: false)],
            ToolSafety.SafeOperation,
            ScrollWebPageToolAsync,
            parallelizable: false,
            exemptFromRepeatGuard: true) { OnScreenOnly = true },   // repeated "scroll down" is real progress, not spinning

        .. BrowsingTools(),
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
