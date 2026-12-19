using Nexaflow.Localization;

namespace Nexaflow.Features.Web.Model;

/// <summary>What was wrong with a site's certificate, as the browser found it.</summary>
public enum WebCertificateError
{
    /// <summary>Issued to another name than the site's.</summary>
    NameMismatch,

    /// <summary>Past its end, or not yet begun.</summary>
    Expired,

    /// <summary>Withdrawn by whoever issued it.</summary>
    Revoked,

    /// <summary>Not issued by anyone the browser trusts, or not readable as a certificate.</summary>
    Invalid,
}

/// <summary>
/// A page the browser stopped before showing because the site's certificate failed it: where it was going, what was wrong, and the
/// certificate shown. The person may go back, or on to the site anyway (<see cref="ILiveWebPage.ProceedPast"/>) for as long as the
/// browser runs.
/// </summary>
public sealed record CertificateProblem(Uri Address, WebCertificateError Error, WebCertificate? Certificate)
{
    public string Heading => Str.Format("Web.Certificate.Heading", Address.Host);

    public string Reason => Str.Get(Error switch
    {
        WebCertificateError.NameMismatch => "Web.Certificate.NameMismatch",
        WebCertificateError.Expired      => "Web.Certificate.Expired",
        WebCertificateError.Revoked      => "Web.Certificate.Revoked",
        _                                => "Web.Certificate.Invalid",
    });
}
