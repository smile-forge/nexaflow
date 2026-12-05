namespace Nexaflow.Shell.Lifetime;

/// <summary>
/// What a new window opens: an item handed in from outside (<c>--open</c>, Explorer's "Open in Nexaflow") alone, a page deep-linked
/// on the command line (<c>--openTab</c>) alone, or else its workspace's tabs.
/// </summary>
/// <param name="OpenPath">The item handed in from outside; null when none was.</param>
/// <param name="Tab">The page deep-linked on the command line; null when none was.</param>
public sealed record WindowOpening(string? OpenPath, LaunchTab? Tab);

/// <summary>A page named on the command line — <c>--openTab &lt;kind&gt;</c>, each <c>--tabParam key=value</c> its parameters — which a
/// UI journey launches straight into, whether or not the ribbon offers it.</summary>
public sealed record LaunchTab(string Kind, IReadOnlyDictionary<string, string> Params);
