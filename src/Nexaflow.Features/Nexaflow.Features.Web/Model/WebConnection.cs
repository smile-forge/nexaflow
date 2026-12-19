using System.Globalization;
using System.Text.Json;

using Nexaflow.Localization;

namespace Nexaflow.Features.Web.Model;

/// <summary>How safely the page showing came to the browser — what the padlock in the address bar says.</summary>
public enum WebConnectionKind
{
    /// <summary>Nothing crossed a network: a file on this PC, or the browser's own blank page.</summary>
    Local,

    /// <summary>Over HTTPS, with a certificate the browser trusts, and nothing on the page loaded insecurely.</summary>
    Secure,

    /// <summary>Over plain HTTP, or an HTTPS page that loaded part of itself over HTTP: what passes can be read or changed on the way.</summary>
    NotSecure,

    /// <summary>Over HTTPS with a certificate the browser does not trust, gone to anyway.</summary>
    CertificateNotTrusted,
}

/// <summary>A site's certificate, as the browser read it: whom it was issued to and by, and when it holds.</summary>
public sealed record WebCertificate(string IssuedTo, string IssuedBy, DateTimeOffset ValidFrom, DateTimeOffset ValidUntil);

/// <summary>
/// How the page showing came (<see cref="WebConnectionKind"/>), with the certificate a site over HTTPS proved itself with and the
/// protocol it spoke, where the browser has said.
/// </summary>
public sealed record WebConnection(WebConnectionKind Kind, WebCertificate? Certificate = null, string Protocol = "")
{
    /// <summary>A page that came over no network.</summary>
    public static WebConnection Local { get; } = new(WebConnectionKind.Local);

    /// <summary>What an address alone says, before the browser has said more: over HTTPS secure, over HTTP not, anything else local.</summary>
    public static WebConnection ForAddress(Uri? address) => address?.Scheme switch
    {
        "https" => new(WebConnectionKind.Secure),
        "http"  => new(WebConnectionKind.NotSecure),
        _       => Local,
    };

    /// <summary>
    /// What the browser says of the page it shows, in the parameters of DevTools' <c>Security.visibleSecurityStateChanged</c>: its
    /// security state — <c>insecure-broken</c> where a certificate it does not trust was gone past, <c>neutral</c> where an HTTPS page
    /// loaded part of itself over HTTP — and, over HTTPS, its certificate and protocol. A page not over HTTP or HTTPS is local, whatever
    /// the state says. Null when the JSON holds no state.
    /// </summary>
    public static WebConnection? FromSecurityState(string json, Uri? address)
    {
        // A page from this PC crossed no network, whatever the browser makes of it: it is local.
        if (address is { } shown && shown.Scheme != Uri.UriSchemeHttp && shown.Scheme != Uri.UriSchemeHttps) return Local;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("visibleSecurityState", out var visible)
                || !visible.TryGetProperty("securityState", out var state)) return null;

            var kind = state.GetString() switch
            {
                "secure"          => WebConnectionKind.Secure,
                "insecure-broken" => WebConnectionKind.CertificateNotTrusted,
                "insecure"        => WebConnectionKind.NotSecure,
                _ when address?.Scheme == Uri.UriSchemeHttps => WebConnectionKind.NotSecure,
                _                 => ForAddress(address).Kind,
            };

            if (!visible.TryGetProperty("certificateSecurityState", out var tls) || tls.ValueKind != JsonValueKind.Object)
                return new WebConnection(kind);

            var certificate = new WebCertificate(Text(tls, "subjectName"), Text(tls, "issuer"), Seconds(tls, "validFrom"), Seconds(tls, "validTo"));
            return new WebConnection(kind, certificate, Text(tls, "protocol"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    public bool IsSecure  => Kind == WebConnectionKind.Secure;
    public bool IsWarning => Kind is WebConnectionKind.NotSecure or WebConnectionKind.CertificateNotTrusted;
    public bool IsLocal   => Kind == WebConnectionKind.Local;
    public bool HasCertificate => Certificate is not null;

    /// <summary>What the connection is, in a few words: the padlock's tooltip and the heading of what it shows.</summary>
    public string Heading => Str.Get(KeyOf(Kind));

    /// <summary>What that means for what is sent and shown.</summary>
    public string Explanation => Str.Get(KeyOf(Kind) + ".Detail");

    /// <summary>Whom the certificate was issued to; empty without one.</summary>
    public string IssuedTo => Certificate is { } c ? Str.Format("Web.Security.IssuedTo", c.IssuedTo) : string.Empty;

    /// <summary>Who issued the certificate; empty without one.</summary>
    public string IssuedBy => Certificate is { } c ? Str.Format("Web.Security.IssuedBy", c.IssuedBy) : string.Empty;

    /// <summary>Until when the certificate holds, and the protocol spoken; empty without a certificate.</summary>
    public string ValidUntil => Certificate is { } c
        ? Str.Format("Web.Security.ValidUntil", c.ValidUntil.ToLocalTime().ToString("d", CultureInfo.CurrentCulture), Protocol)
        : string.Empty;

    private static string KeyOf(WebConnectionKind kind) => kind switch
    {
        WebConnectionKind.Secure                => "Web.Security.Secure",
        WebConnectionKind.NotSecure             => "Web.Security.NotSecure",
        WebConnectionKind.CertificateNotTrusted => "Web.Security.NotTrusted",
        _                                       => "Web.Security.Local",
    };

    private static string Text(JsonElement owner, string name)
        => owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static DateTimeOffset Seconds(JsonElement owner, string name)
        => owner.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? DateTimeOffset.UnixEpoch.AddSeconds(value.GetDouble())
            : DateTimeOffset.MinValue;
}
