namespace Nexaflow.Features.Web.Model;

/// <summary>
/// The page as the browser showing it has it, for what only the live page can do: go somewhere, step through its history, be
/// pictured, say how far down it is and be scrolled. The view hands its browser over as one once the browser is there; until
/// then, and on a machine where the browser cannot run, a page has none.
/// </summary>
public interface ILiveWebPage
{
    /// <summary>Takes the browser to <paramref name="address"/>.</summary>
    void Navigate(Uri address);

    void GoBack();
    void GoForward();
    void Reload();

    /// <summary>What shows of the page, as a PNG no longer than <paramref name="maxEdge"/> on its longer side; null when there is nothing to picture.</summary>
    Task<byte[]?> CapturePngAsync(double maxEdge, CancellationToken ct);

    /// <summary>Where the page is scrolled to; null when the page cannot say.</summary>
    Task<WebScrollInfo?> ReadScrollAsync(CancellationToken ct);

    /// <summary>Scrolls by <paramref name="fraction"/> of the viewport's height — up when negative — and lets the page settle.</summary>
    Task ScrollByViewportFractionAsync(double fraction, CancellationToken ct);
}
