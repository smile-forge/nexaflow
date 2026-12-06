using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

using Microsoft.Web.WebView2.Core;

using Nexaflow.Features.Web.Model;

namespace Nexaflow.Features.Web.Views;

/// <summary>
/// The browser in a Web tab, as the tab drives it: the platform's own engine (<see cref="NativeWebView"/>), told to be Edge
/// WebView2 and where to keep the user's cookies and sign-ins, and read through WebView2's own interface for what NativeWebView
/// does not report — the document's title as it changes, the history changing, and a picture of the page. It is the tab's
/// <see cref="ILiveWebPage"/>.
/// </summary>
internal sealed class BrowserPage : ILiveWebPage, IDisposable
{
    /// <summary>How long a scroll is given to settle — and lazy content to arrive — before the page is pictured again.</summary>
    private static readonly TimeSpan ScrollSettle = TimeSpan.FromMilliseconds(250);

    private readonly NativeWebView _view;
    private CoreWebView2? _core;
    private bool _unavailable;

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

    /// <summary>The browser has arrived at an address.</summary>
    public event Action<string>? NavigationCompleted;

    /// <summary>The document has retitled itself.</summary>
    public event Action<string>? TitleChanged;

    /// <summary>The history has changed: whether there is now somewhere to go back, and forward, to.</summary>
    public event Action<bool, bool>? HistoryChanged;

    /// <summary>The browser could not start. Raised once.</summary>
    public event Action<BrowserAvailability>? Unavailable;

    /// <summary>The document's title, or empty before one is known.</summary>
    public string DocumentTitle => _core?.DocumentTitle ?? string.Empty;

    /// <summary>Starts the browser on <paramref name="address"/>: it goes there as soon as it is made.</summary>
    public void Start(Uri address) => _view.Source = address;

    public void Navigate(Uri address) => _view.Navigate(address);
    public void GoBack()    => _view.GoBack();
    public void GoForward() => _view.GoForward();
    public void Reload()    => _view.Refresh();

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

    private void OnEnvironmentRequested(object? sender, WebViewEnvironmentRequestedEventArgs e)
    {
        if (e is WindowsWebView2EnvironmentRequestedEventArgs webView2) webView2.UserDataFolder = UserDataFolder;
    }

    private void OnAdapterCreated(object? sender, WebViewAdapterEventArgs e)
    {
        Unhook();
        if (e.TryGetPlatformHandle() is not IWindowsWebView2PlatformHandle handle) return;

        _core = CoreWebView2.CreateFromComICoreWebView2(handle.CoreWebView2);
        _core.DocumentTitleChanged += OnDocumentTitleChanged;
        _core.HistoryChanged       += OnHistoryChanged;
    }

    private void OnAdapterDestroyed(object? sender, WebViewAdapterEventArgs e) => Unhook();

    private void OnNavigationStarted(object? sender, WebViewNavigationStartingEventArgs e)
        => NavigationStarting?.Invoke(e.Request?.ToString() ?? string.Empty);

    /// <summary>Where the browser now is: the address it settled on — after any redirect — rather than the one it was asked for.</summary>
    private void OnNavigationCompleted(object? sender, WebViewNavigationCompletedEventArgs e)
        => NavigationCompleted?.Invoke(_core?.Source ?? _view.Source?.ToString() ?? e.Request?.ToString() ?? string.Empty);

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
        if (_core is not { } core) return;
        _core = null;
        try
        {
            core.DocumentTitleChanged -= OnDocumentTitleChanged;
            core.HistoryChanged       -= OnHistoryChanged;
        }
        catch (COMException) { /* the browser went first */ }
    }

    public void Dispose()
    {
        _view.EnvironmentRequested -= OnEnvironmentRequested;
        _view.AdapterCreated       -= OnAdapterCreated;
        _view.AdapterDestroyed     -= OnAdapterDestroyed;
        _view.NavigationStarted    -= OnNavigationStarted;
        _view.NavigationCompleted  -= OnNavigationCompleted;
        _view.PropertyChanged      -= OnViewPropertyChanged;
        Unhook();
    }
}
