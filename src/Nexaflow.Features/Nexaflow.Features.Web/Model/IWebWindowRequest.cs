namespace Nexaflow.Features.Web.Model;

/// <summary>
/// A page asking for a window of its own — a link with <c>target="_blank"</c>, <c>window.open</c> — held while a Web tab is opened to
/// be that window. The tab's browser takes it over before it goes anywhere, so the page that asked keeps its hold on the window
/// (<c>window.opener</c>, which a sign-in pop-up reports back through); a request no tab takes is declined, and the page is told it
/// has no window.
/// </summary>
public interface IWebWindowRequest
{
    /// <summary>Where the window is to go; <c>about:blank</c> for one the page writes itself.</summary>
    Uri Address { get; }

    /// <summary>Tells the page it gets no window. Does nothing once the request has been taken over or declined.</summary>
    void Decline();
}
