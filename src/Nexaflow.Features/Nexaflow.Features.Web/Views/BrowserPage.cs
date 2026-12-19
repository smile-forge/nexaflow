using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;


using Microsoft.Web.WebView2.Core;

using Nexaflow.Features.Web.Model;
using Nexaflow.Visuals.Avalonia.Common.Input;

namespace Nexaflow.Features.Web.Views;

/// <summary>
/// The browser in a Web tab, as the tab drives it: the platform's own engine (<see cref="NativeWebView"/>), told to be Edge
/// WebView2 and where to keep the user's cookies and sign-ins, and read through WebView2's own interface for what NativeWebView
/// does not report — the document's title as it changes, the history changing, a picture of the page, a window a page asks for, a
/// window closed by its page, finding in the page, its zoom, printing, how safely the page came and a certificate the browser would
/// not trust, the browser failing, a download a page begins, and the keys pressed in the page, offered to the tab before the page.
/// It is the tab's <see cref="ILiveWebPage"/>.
/// </summary>
internal sealed class BrowserPage : ILiveWebPage, IDisposable
{
    /// <summary>How long a scroll is given to settle — and lazy content to arrive — before the page is pictured again.</summary>
    private static readonly TimeSpan ScrollSettle = TimeSpan.FromMilliseconds(250);

    /// <summary>The DevTools event that says how safely the page shown came.</summary>
    private const string SecurityStateEvent = "Security.visibleSecurityStateChanged";

    private readonly NativeWebView _view;
    private CoreWebView2? _core;
    private BrowserController? _controller;
    private CoreWebView2DevToolsProtocolEventReceiver? _security;
    private NewWebWindow? _adopting;
    private Uri? _navigatingTo;
    private string? _proceedingTo;
    private bool _browserGone;
    private bool _unavailable;

    /// <summary>Whether the page's sound is held back: from the start, so a page is never heard before it is let be.</summary>
    private bool _muted = true;

    public BrowserPage(NativeWebView view)
    {
        _view = view;

        // WebView2 only: the pictures, titles and history below are read through its interface, and a machine without it gets
        // the fallback panel and its install link rather than a legacy engine.
        _view.AdapterPreference = [WebViewAdapterType.WebView2];

        _view.EnvironmentRequested += OnEnvironmentRequested;
        _view.AdapterCreated       += OnAdapterCreated;
        _view.AdapterDestroyed     += OnAdapterDestroyed;
        _view.NavigationStarted    += OnNavigationStarted;
        _view.NavigationCompleted  += OnNavigationCompleted;
        _view.NewWindowRequested   += OnNewWindowRequested;
        _view.PropertyChanged      += OnViewPropertyChanged;
    }

    /// <summary>
    /// Where the browser keeps its cache, cookies and sign-ins: per user and per machine, under LocalAppData. WebView2's own
    /// default is beside the executable, which an installed build has in Program Files — read-only for a standard user, where
    /// the browser would not start.
    /// </summary>
    public static string UserDataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Smile", "nexaflow", "WebView2");

    /// <summary>The browser has set off for an address.</summary>
    public event Action<string>? NavigationStarting;

    /// <summary>The browser has arrived at an address — or failed to, when the flag is false.</summary>
    public event Action<string, bool>? NavigationCompleted;

    /// <summary>The document has retitled itself.</summary>
    public event Action<string>? TitleChanged;

    /// <summary>The history has changed: whether there is now somewhere to go back, and forward, to.</summary>
    public event Action<bool, bool>? HistoryChanged;

    /// <summary>The browser could not start. Raised once.</summary>
    public event Action<BrowserAvailability>? Unavailable;

    /// <summary>A page asks for a window of its own. Declined when nothing takes it.</summary>
    public event Action<NewWebWindow>? WindowRequested;

    /// <summary>A page that a script opened has closed its window.</summary>
    public event Action? WindowClosing;

    /// <summary>The page's zoom has changed — from inside the page, with Ctrl+wheel or Ctrl+plus, as from the tab.</summary>
    public event Action<double>? ZoomChanged;

    /// <summary>What finding in the page has found: how many matches, and which is chosen, counted from 1.</summary>
    public event Action<int, int>? FindChanged;

    /// <summary>The browser says how safely the page shown came.</summary>
    public event Action<WebConnection>? ConnectionChanged;

    /// <summary>A page was stopped before it showed: its site's certificate failed.</summary>
    public event Action<CertificateProblem>? CertificateRejected;

    /// <summary>The page stopped working: its process ended or hung, or the whole browser did.</summary>
    public event Action? Crashed;

    /// <summary>The browser has ended, and must be made again for <see cref="Reload"/> to show anything.</summary>
    public event Action? RestartNeeded;

    /// <summary>The whole browser ended: its window can no longer be sized or shown, and is to be taken out of the tab until it is
    /// started again (<see cref="RestartNeeded"/>).</summary>
    public event Action? BrowserEnded;

    /// <summary>The page's address changed: a new page's, a redirect landing, or a site moving within one page (history.pushState, a
    /// #fragment), which starts no navigation.</summary>
    public event Action<string>? AddressChanged;

    /// <summary>A link Ctrl+clicked in the page, to open in a tab behind this one.</summary>
    public event Action<Uri>? BackgroundTabRequested;

    /// <summary>Whether the browser offers to save the passwords typed into its pages, and fills them in again. On unless the
    /// workspace turns it off.</summary>
    public bool SavesPasswords { get; set; } = true;

    /// <summary>The page went full screen — a video's button, say — or left it.</summary>
    public event Action<bool>? FullScreenChanged;

    /// <summary>The page began or stopped playing sound, heard or held back.</summary>
    public event Action<bool>? PlayingSoundChanged;

    /// <summary>The site's icon, as PNG bytes, as the page shows a new one; null where it has none.</summary>
    public event Action<byte[]?>? SiteIconChanged;

    /// <summary>A page has begun a download. Left to the browser's own window when nothing takes it.</summary>
    public event Action<IWebDownloadRequest>? DownloadRequested;

    /// <summary>
    /// A key pressed in the page, as Avalonia names it and with the modifiers held, offered to the tab before the page: true takes it
    /// from the page.
    /// </summary>
    public Func<Key, KeyModifiers, bool>? OfferKey { get; set; }

    /// <summary>The document's title, or empty before one is known.</summary>
    public string DocumentTitle => _core?.DocumentTitle ?? string.Empty;

    /// <summary>Starts the browser on <paramref name="address"/>: it goes there as soon as it is made.</summary>
    public void Start(Uri address) => _view.Source = address;

    /// <summary>
    /// Starts the browser as the window <paramref name="window"/> is: taken over as soon as it is made, before it goes anywhere, and
    /// sent on by the page that asked for it.
    /// </summary>
    public void Adopt(NewWebWindow window)
    {
        if (_core is { } core) window.AdoptInto(core);
        else _adopting = window;
    }

    /// <summary>Goes to <paramref name="address"/> — or, with the browser ended, makes it where the browser starts again.</summary>
    public void Navigate(Uri address)
    {
        if (_browserGone) _view.Source = address;
        else _view.Navigate(address);
    }
    public void GoBack()    => _view.GoBack();
    public void GoForward() => _view.GoForward();

    /// <summary>Fetches the page again — or, where the whole browser has ended, asks for it to be made again on the page.</summary>
    public void Reload()
    {
        if (!_browserGone)
        {
            _view.Refresh();
            return;
        }
        _browserGone = false;
        RestartNeeded?.Invoke();
    }

    public async Task<byte[]?> CapturePngAsync(double maxEdge, CancellationToken ct)
    {
        if (_core is not { } core) return null;

        using var raw = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, raw);
        ct.ThrowIfCancellationRequested();

        raw.Position = 0;
        using var full = new Bitmap(raw);
        var longest = Math.Max(full.PixelSize.Width, full.PixelSize.Height);
        if (longest <= maxEdge) return raw.ToArray();

        // Downscaled so an upload stays cheap: the longer side to maxEdge, the shorter in proportion.
        var scale = maxEdge / longest;
        using var small = full.CreateScaledBitmap(
            new PixelSize(Math.Max(1, (int)Math.Round(full.PixelSize.Width * scale)), Math.Max(1, (int)Math.Round(full.PixelSize.Height * scale))),
            BitmapInterpolationMode.HighQuality);
        using var png = new MemoryStream();
        small.Save(png, PngBitmapEncoderOptions.Default);
        return png.ToArray();
    }

    public async Task<WebScrollInfo?> ReadScrollAsync(CancellationToken ct)
    {
        if (_core is null) return null;
        var json = await _view.InvokeScript(WebScrollInfo.ReadScript);
        ct.ThrowIfCancellationRequested();
        return WebScrollInfo.Parse(json);
    }

    public async Task ScrollByViewportFractionAsync(double fraction, CancellationToken ct)
    {
        // Nothing to scroll is no reason to wait: an assistant scrolling a page with no browser would pay the settle for nothing.
        if (_core is null) return;
        await _view.InvokeScript(WebScrollInfo.ScrollScript(fraction));
        await Task.Delay(ScrollSettle, ct);
    }

    public async Task FindAsync(string term, bool matchCase)
    {
        if (_core is not { } core) return;
        try
        {
            var options = core.Environment.CreateFindOptions();
            options.FindTerm                  = term;
            options.IsCaseSensitive           = matchCase;
            options.ShouldHighlightAllMatches = true;
            options.SuppressDefaultFindDialog = true;
            await core.Find.StartAsync(options);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            // The page went, or would not be searched: nothing is found.
            FindChanged?.Invoke(0, 0);
        }
    }

    public void FindNext()     => WithFind(find => find.FindNext());
    public void FindPrevious() => WithFind(find => find.FindPrevious());
    public void StopFinding()  => WithFind(find => find.Stop());

    public void SetZoom(double factor)
    {
        if (_controller is { } controller && Math.Abs(controller.Zoom - factor) > 0.001) controller.Zoom = factor;
    }

    public void Print()
    {
        try { _core?.ShowPrintUI(CoreWebView2PrintDialogKind.Browser); }
        catch (COMException) { /* the browser went first */ }
    }

    public void ProceedPast(Uri address)
    {
        _proceedingTo = address.Host;
        _view.Navigate(address);
    }

    /// <summary>Holds the page's sound back, or lets it be heard: kept, and given to each browser the view makes.</summary>
    public void SetMuted(bool muted)
    {
        _muted = muted;
        if (_core is not { } core) return;
        try { core.IsMuted = muted; }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { /* the browser went first */ }
    }

    /// <summary>Asks the page to leave full screen — its window closed, or its tab left — as its own Escape would.</summary>
    public void LeaveFullScreen()
    {
        if (_core is { } core) _ = LeaveFullScreenAsync(core);
    }

    private static async Task LeaveFullScreenAsync(CoreWebView2 core)
    {
        try { await core.ExecuteScriptAsync("document.fullscreenElement && document.exitFullscreen()"); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { /* the browser went first */ }
    }

    private void WithFind(Action<CoreWebView2Find> act)
    {
        if (_core is not { } core) return;
        try { act(core.Find); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException) { /* the page went first */ }
    }

    private void OnEnvironmentRequested(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        if (e is WindowsWebView2EnvironmentRequestedEventArgs webView2) webView2.UserDataFolder = UserDataFolder;
    }

    /// <summary>The browser is made: heard through WebView2's own interface, and — for a tab that is a window a page asked for —
    /// handed to that page before it goes anywhere.</summary>
    private void OnAdapterCreated(object? sender, WebViewAdapterEventArgs e)
    {
        Unhook();
        if (e.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle handle) return;

        var core = _core = CoreWebView2.CreateFromComICoreWebView2(handle.CoreWebView2);
        core.DocumentTitleChanged           += OnDocumentTitleChanged;
        core.HistoryChanged                 += OnHistoryChanged;
        core.SourceChanged                  += OnSourceChanged;
        core.ContainsFullScreenElementChanged += OnFullScreenChanged;
        core.IsDocumentPlayingAudioChanged  += OnPlayingSoundChanged;
        core.FaviconChanged                 += OnSiteIconChanged;
        core.IsMuted                         = _muted;
        core.Settings.IsPasswordAutosaveEnabled = SavesPasswords;
        core.NewWindowRequested             += OnCoreNewWindowRequested;
        core.WindowCloseRequested           += OnWindowCloseRequested;
        core.ServerCertificateErrorDetected += OnCertificateError;
        core.ProcessFailed                  += OnProcessFailed;
        core.DownloadStarting               += OnDownloadStarting;
        core.Find.MatchCountChanged         += OnFindChanged;
        core.Find.ActiveMatchIndexChanged   += OnFindChanged;

        _security = core.GetDevToolsProtocolEventReceiver(SecurityStateEvent);
        _security.DevToolsProtocolEventReceived += OnSecurityState;
        _ = HearSecurityAsync(core);

        _controller = BrowserController.Take(handle.CoreWebView2Controller, OnBrowserKey, factor => ZoomChanged?.Invoke(factor));

        if (_adopting is { } window)
        {
            _adopting = null;
            window.AdoptInto(core);
        }
    }

    /// <summary>Asks the browser to say how safely each page comes — DevTools' Security domain, which raises <see cref="SecurityStateEvent"/>.</summary>
    private static async Task HearSecurityAsync(CoreWebView2 core)
    {
        try { await core.CallDevToolsProtocolMethodAsync("Security.enable", "{}"); }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException)
        {
            // The padlock says what the address alone says.
        }
    }

    private void OnAdapterDestroyed(object? sender, WebViewAdapterEventArgs e) => Unhook();

    private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
    {
        _navigatingTo = e.Request;
        NavigationStarting?.Invoke(e.Request?.ToString() ?? string.Empty);
    }

    /// <summary>Where the browser now is: the address it settled on — after any redirect — rather than the one it was asked for.</summary>
    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
        => NavigationCompleted?.Invoke(_core?.Source ?? _view.Source?.ToString() ?? e.Request?.ToString() ?? string.Empty, e.IsSuccess);

    /// <summary>NativeWebView hands WebView2's window request on first: marked handled so it never opens WebView2's own window.</summary>
    private void OnNewWindowRequested(object? sender, WebViewNewWindowRequestedEventArgs e) => e.Handled = true;

    /// <summary>The same request, as WebView2 raises it: held until a Web tab takes it over.</summary>
    private void OnCoreNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        // Ctrl+click, as in any browser: the link opens in a tab behind this one, with no tie to this page — the window it would have
        // been is not made. Ctrl+Shift+click, like any other new window, comes to the front.
        if (e.IsUserInitiated && SystemInput.Current.HeldModifiers == KeyModifiers.Control && BackgroundTabRequested is { } behind
            && Uri.TryCreate(e.Uri, UriKind.Absolute, out var link) && link.Scheme is "http" or "https" or "file")
        {
            e.Handled = true;
            behind(link);
            return;
        }

        var window = new NewWebWindow(e);
        if (WindowRequested is { } requested) requested(window);
        else window.Decline();
    }

    private void OnWindowCloseRequested(object? sender, object e) => WindowClosing?.Invoke();

    /// <summary>
    /// A certificate the browser does not trust. The site the person chose to go on to anyway is let past; a page being gone to is
    /// stopped and its problem told; anything else the page loads from such a site — an image, a frame — is simply not loaded.
    /// </summary>
    private void OnCertificateError(object? sender, CoreWebView2ServerCertificateErrorDetectedEventArgs e)
    {
        if (!Uri.TryCreate(e.RequestUri, UriKind.Absolute, out var address))
        {
            e.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
            return;
        }
        if (string.Equals(address.Host, _proceedingTo, StringComparison.OrdinalIgnoreCase))
        {
            e.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
            return;
        }

        e.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
        if (_navigatingTo is { } going && Uri.Compare(going, address, UriComponents.HttpRequestUrl, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0)
            CertificateRejected?.Invoke(new CertificateProblem(address, ErrorOf(e.ErrorStatus), CertificateOf(e.ServerCertificate)));
    }

    private static WebCertificateError ErrorOf(CoreWebView2WebErrorStatus status) => status switch
    {
        CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect => WebCertificateError.NameMismatch,
        CoreWebView2WebErrorStatus.CertificateExpired               => WebCertificateError.Expired,
        CoreWebView2WebErrorStatus.CertificateRevoked               => WebCertificateError.Revoked,
        _                                                           => WebCertificateError.Invalid,
    };

    private static WebCertificate? CertificateOf(CoreWebView2Certificate? certificate)
    {
        if (certificate is null) return null;
        try
        {
            return new WebCertificate(certificate.Subject, certificate.Issuer, At(certificate.ValidFrom), At(certificate.ValidTo));
        }
        catch (COMException)
        {
            return null;
        }

        static DateTimeOffset At(DateTime when)
            => new(when.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(when, DateTimeKind.Utc) : when);
    }

    private void OnSecurityState(object? sender, CoreWebView2DevToolsProtocolEventReceivedEventArgs e)
    {
        var shown = Uri.TryCreate(_core?.Source, UriKind.Absolute, out var source) ? source : null;
        if (WebConnection.FromSecurityState(e.ParameterObjectAsJson, shown) is { } connection) ConnectionChanged?.Invoke(connection);
    }

    /// <summary>
    /// The page's process ended or hung, or the whole browser did: the page has stopped working. A frame's, a helper's or the GPU's
    /// process the browser makes again by itself.
    /// </summary>
    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                _browserGone = true;
                BrowserEnded?.Invoke();
                Crashed?.Invoke();
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                Crashed?.Invoke();
                break;
        }
    }

    private void OnSourceChanged(object? sender, CoreWebView2SourceChangedEventArgs e)
    {
        if (_core is not { } core) return;
        try { AddressChanged?.Invoke(core.Source); }
        catch (COMException) { /* the page went first */ }
    }

    private void OnFullScreenChanged(object? sender, object e)
    {
        if (_core is not { } core) return;
        try { FullScreenChanged?.Invoke(core.ContainsFullScreenElement); }
        catch (COMException) { /* the page went first */ }
    }

    private void OnPlayingSoundChanged(object? sender, object e)
    {
        if (_core is not { } core) return;
        try { PlayingSoundChanged?.Invoke(core.IsDocumentPlayingAudio); }
        catch (COMException) { /* the page went first */ }
    }

    /// <summary>The page shows a new site icon, read as PNG; none where the page names none.</summary>
    private async void OnSiteIconChanged(object? sender, object e)
    {
        if (_core is not { } core) return;
        try
        {
            if (string.IsNullOrEmpty(core.FaviconUri))
            {
                SiteIconChanged?.Invoke(null);
                return;
            }
            using var picture = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            using var bytes   = new MemoryStream();
            await picture.CopyToAsync(bytes);
            SiteIconChanged?.Invoke(bytes.Length > 0 ? bytes.ToArray() : null);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or IOException)
        {
            // The page went before its icon was read: the next one says again.
        }
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        if (DownloadRequested is { } requested) requested(new NewWebDownload(e));
    }

    private void OnFindChanged(object? sender, object e)
    {
        if (_core is not { } core) return;
        try { FindChanged?.Invoke(core.Find.MatchCount, core.Find.ActiveMatchIndex); }
        catch (COMException) { /* the page went first */ }
    }

    /// <summary>A key the browser hands over, in Windows' own code with no modifiers of its own: named, and the modifiers held with it
    /// read, by the system's answer (<see cref="SystemInput"/>), then offered to the tab.</summary>
    private bool OnBrowserKey(BrowserKeyPress press)
    {
        if (OfferKey is not { } offer) return false;
        var system = SystemInput.Current;
        var key = system.KeyFromNativeCode((int)press.VirtualKey, press.KeyData);
        return key != Key.None && offer(key, system.HeldModifiers);
    }

    private void OnDocumentTitleChanged(object? sender, object e) => TitleChanged?.Invoke(DocumentTitle);

    private void OnHistoryChanged(object? sender, object e) => HistoryChanged?.Invoke(_view.CanGoBack, _view.CanGoForward);

    /// <summary>NativeWebView says why its browser would not start in its <c>AdapterInfo</c>; that is the moment the tab falls back.</summary>
    private void OnViewPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (_unavailable || e.Property != NativeWebView.AdapterInfoProperty) return;
        if (BrowserAvailability.Reported(e.NewValue as WebViewAdapterInfo) is not { } reason) return;

        _unavailable = true;
        Unavailable?.Invoke(reason);
    }

    private void Unhook()
    {
        _controller?.Dispose();
        _controller = null;

        if (_core is not { } core) return;
        _core = null;
        try
        {
            core.DocumentTitleChanged           -= OnDocumentTitleChanged;
            core.HistoryChanged                 -= OnHistoryChanged;
            core.SourceChanged                  -= OnSourceChanged;
            core.ContainsFullScreenElementChanged -= OnFullScreenChanged;
            core.IsDocumentPlayingAudioChanged  -= OnPlayingSoundChanged;
            core.FaviconChanged                 -= OnSiteIconChanged;
            core.NewWindowRequested             -= OnCoreNewWindowRequested;
            core.WindowCloseRequested           -= OnWindowCloseRequested;
            core.ServerCertificateErrorDetected -= OnCertificateError;
            core.ProcessFailed                  -= OnProcessFailed;
            core.DownloadStarting               -= OnDownloadStarting;
            core.Find.MatchCountChanged         -= OnFindChanged;
            core.Find.ActiveMatchIndexChanged   -= OnFindChanged;
            if (_security is { } security) security.DevToolsProtocolEventReceived -= OnSecurityState;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            // The browser went first: its interface answers in a COM error, or the SDK's own refusal once it is disposed.
        }
        _security = null;
    }

    public void Dispose()
    {
        _view.EnvironmentRequested -= OnEnvironmentRequested;
        _view.AdapterCreated       -= OnAdapterCreated;
        _view.AdapterDestroyed     -= OnAdapterDestroyed;
        _view.NavigationStarted    -= OnNavigationStarted;
        _view.NavigationCompleted  -= OnNavigationCompleted;
        _view.NewWindowRequested   -= OnNewWindowRequested;
        _view.PropertyChanged      -= OnViewPropertyChanged;
        Unhook();

        // A window never made: the page that asked for it is told it has none.
        _adopting?.Decline();
        _adopting = null;
    }
}
