namespace Nexaflow.Features.Common.ClientTools;

/// <summary>
/// Tools a feature offers the assistant on every page, whatever is open — where <see cref="IPageViewModel.GetClientTools"/> offers a
/// page's own only while that page is the one in front of the reader. For what the assistant should always be able to reach: the help
/// the app ships, say, which a model not trained on Nexaflow cannot answer from.
/// <para>
/// Found like any contract a feature implements, and made once for each workspace's assistant by the feature injection, so its
/// constructor takes what a registration's can.
/// </para>
/// </summary>
public interface IStandingClientTools
{
    /// <summary>The tools, as the assistant is offered them on every request.</summary>
    IReadOnlyList<IClientTool> Tools { get; }
}
