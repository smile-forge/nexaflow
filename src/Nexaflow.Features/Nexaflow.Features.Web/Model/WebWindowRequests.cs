namespace Nexaflow.Features.Web.Model;

/// <summary>
/// The window requests on their way to the Web tabs opened for them. A tab is opened by its parameters, which are text, so a request is
/// held here under a token the tab's parameters carry, and claimed as the tab's page is made. One per Web registration, so one per
/// workspace runtime, whose tabs are the only ones opened through it.
/// </summary>
public sealed class WebWindowRequests
{
    /// <summary>The page parameter carrying a request's token.</summary>
    public const string Parameter = "window";

    private readonly Lock _gate = new();
    private readonly Dictionary<string, IWebWindowRequest> _held = new(StringComparer.Ordinal);

    /// <summary>Holds <paramref name="request"/>, and returns the parameters of a Web tab to take it over.</summary>
    public Dictionary<string, string> Hold(IWebWindowRequest request)
    {
        var token = Guid.NewGuid().ToString("N");
        lock (_gate) _held[token] = request;
        return new Dictionary<string, string> { ["path"] = request.Address.ToString(), [Parameter] = token };
    }

    /// <summary>
    /// The request a tab opened with <paramref name="pageParams"/> takes over, no longer held; null for a tab opened for none, or for
    /// one whose request has gone — a tab of a restored tab set carries a token from another session.
    /// </summary>
    public IWebWindowRequest? Claim(IReadOnlyDictionary<string, string>? pageParams)
    {
        if (pageParams?.GetValueOrDefault(Parameter) is not { } token) return null;
        lock (_gate) return _held.Remove(token, out var request) ? request : null;
    }

    /// <summary>Declines the request <paramref name="pageParams"/> were made for, when no tab claimed it — none could be opened.</summary>
    public void Release(IReadOnlyDictionary<string, string> pageParams) => Claim(pageParams)?.Decline();
}
