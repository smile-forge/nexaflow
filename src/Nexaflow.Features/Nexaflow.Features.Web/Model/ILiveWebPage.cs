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

    /// <summary>Finds <paramref name="term"/> in the page, highlighting every match and choosing the first.</summary>
    Task FindAsync(string term, bool matchCase);

    /// <summary>Chooses the next match, round to the first after the last.</summary>
    void FindNext();

    /// <summary>Chooses the match before, round to the last before the first.</summary>
    void FindPrevious();

    /// <summary>Ends finding: the highlights go.</summary>
    void StopFinding();

    /// <summary>Draws the page at <paramref name="factor"/> of its size.</summary>
    void SetZoom(double factor);

    /// <summary>Opens the browser's print preview, which prints or saves the page as a PDF.</summary>
    void Print();

    /// <summary>Goes to <paramref name="address"/> although its site's certificate failed (<see cref="CertificateProblem"/>): the
    /// browser lets that site past for as long as it runs.</summary>
    void ProceedPast(Uri address);

    /// <summary>Holds the page's sound back, or lets it be heard.</summary>
    void SetMuted(bool muted);
}
