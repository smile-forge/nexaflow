using Avalonia.Platform;

using Nexaflow.Localization;

namespace Nexaflow.Features.Web.Views;

/// <summary>
/// Why a Web tab has no browser, as the reader is told it: the Edge WebView2 runtime is not on this machine — the one cause the
/// fallback panel offers a fix for, its install link — or the browser would not start for another reason.
/// </summary>
/// <param name="RuntimeMissing">True when the runtime itself is missing.</param>
/// <param name="Message">A sentence fit to show the reader.</param>
internal sealed record BrowserAvailability(bool RuntimeMissing, string Message)
{
    /// <summary>Asked before a browser is made: what <paramref name="runtime"/> says of the WebView2 runtime, or null when it is there.</summary>
    public static BrowserAvailability? BeforeStart(DetailedWebViewAdapterInfo runtime)
        => runtime is { IsSupported: true, IsInstalled: true } ? null : Missing();

    /// <summary>
    /// Asked of the browser's own account of itself (<c>NativeWebView.AdapterInfo</c>), which names the reason it could not
    /// start when it could not: null while it has none.
    /// </summary>
    public static BrowserAvailability? Reported(WebViewAdapterInfo? info) => info switch
    {
        DetailedWebViewAdapterInfo { IsInstalled: false }                    => Missing(),
        DetailedWebViewAdapterInfo { UnavailableReason: { Length: > 0 } }    => new(false, Str.Get("Web.Browser.CouldNotStart")),
        DetailedWebViewAdapterInfo { IsSupported: false }                    => new(false, Str.Get("Web.Browser.CouldNotStart")),
        _                                                                    => null,
    };

    private static BrowserAvailability Missing() => new(true, Str.Get("Web.Browser.RuntimeMissing"));
}
