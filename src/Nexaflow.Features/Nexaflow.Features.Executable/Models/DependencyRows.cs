using System;
using System.Collections.Generic;
using System.Linq;
using Nexaflow.Features.Executable.Services;
using Nexaflow.Localization;

namespace Nexaflow.Features.Executable.Models;

/// <summary>
/// The import graph in words: a tree row per module, the line that says what a picked module is, what its function list lists, and
/// how much of the graph there is still to open. The diagram is <see cref="DependencyMermaid"/>'s; this is everything else the
/// Dependencies section says about the same walk.
/// </summary>
internal static class DependencyRows
{
    /// <summary>The walk as tree rows, every module open, an unopened one marked "+" where the diagram draws a chip.</summary>
    public static InspectorNode Tree(DependencyNode node)
    {
        string detail = node.Kind switch
        {
            DependencyKind.ApiSet  => Str.Get("Executable.Inspector.APISetResolvedByTheLoader"),
            DependencyKind.Missing => Str.Get("Executable.Inspector.NotFoundOnTheLoaderSearch"),
            DependencyKind.Cycle   => node.Path is { } p ? Str.Format("Executable.Deps.AlreadyShownAboveFormat", p) : Str.Get("Executable.Deps.AlreadyShownAbove"),
            DependencyKind.Elided  => Str.Get("Executable.Inspector.NotExpandedLimitReached"),
            _                      => node.Path ?? "",
        };
        // "N functions used", not "N imports": the number counts what the parent pulls out of this
        // module, which says nothing about how many modules open up behind it.
        if (node.ImportedFunctionCount > 0)
            detail = node.ImportedFunctionCount == 1 ? Str.Format("Executable.Deps.FunctionUsedFormat", node.ImportedFunctionCount, detail) : Str.Format("Executable.Deps.FunctionsUsedFormat", node.ImportedFunctionCount, detail);
        if (node.Walked && node.Children.Count > 0)
            detail = Str.Format("Executable.Deps.ModulesPrefixFormat", node.Children.Count, detail);
        if (node.IsDelayLoad)     detail = Str.Format("Executable.Deps.DelayLoadedPrefixFormat", detail);

        var row = new InspectorNode(node.CanExpand ? $"+ {node.Name}" : node.Name, detail)
        {
            Payload    = node,
            IsExpanded = true,
        };
        foreach (var child in node.Children) row.Children.Add(Tree(child));
        return row;
    }

    /// <summary>How many modules the walk found, and how many still have more behind them.</summary>
    public static string Summary(DependencyGraph graph)
    {
        int expandable = Flatten(graph.Root).Count(n => n.CanExpand);
        return expandable == 0
            ? Str.Format("Executable.Deps.AllShownFormat", graph.NodeCount)
            : Str.Format("Executable.Deps.ExpandableFormat", graph.NodeCount, expandable);
    }

    /// <summary>The one-line "what is this" under a picked module's name.</summary>
    public static string Describe(DependencyNode node, bool isRoot)
    {
        var parts = new List<string>(3)
        {
            isRoot ? Str.Get("Executable.Inspector.CurrentFile") : node.Kind switch
            {
                DependencyKind.ApiSet  => Str.Get("Executable.Inspector.APISetResolvedByTheLoader"),
                DependencyKind.Missing => Str.Get("Executable.Inspector.NotFoundOnTheLoaderSearch"),
                DependencyKind.Cycle   => Str.Get("Executable.Inspector.AlreadyShownElsewhereInTheTree"),
                DependencyKind.Elided  => Str.Get("Executable.Inspector.NotExpandedTheWalkHitIts"),
                _                      => node.Path ?? Str.Get("Executable.Inspector.Resolved"),
            },
        };
        if (node.IsDelayLoad) parts.Add(Str.Get("Executable.Deps.DelayLoaded"));
        if (node.Walked)      parts.Add(Str.Format("Executable.Deps.ModulesBehindFormat", node.Children.Count));

        return string.Join(" · ", parts);
    }

    /// <summary>
    /// What a picked module's function list is a list <i>of</i>. Worth spelling out: the functions belong to the edge, not to the
    /// module — they are what its importer uses, not everything it offers.
    /// </summary>
    public static string FunctionsCaption(DependencyNode node, bool isRoot) => node switch
    {
        // The root is the file you opened: the list is empty because nothing here imports *from* it,
        // not because it is a leaf. Saying "nothing is imported" would read as a fact about the file.
        _ when isRoot                                => Str.Get("Executable.Inspector.ThisIsTheFileYouAre"),
        { ImportedFunctionCount: 0, Kind: DependencyKind.Cycle }
                                                     => Str.Get("Executable.Inspector.ShownHereAsARepeatSee"),
        { ImportedFunctionCount: 0 }                 => Str.Get("Executable.Inspector.NothingIsImportedFromItBy"),
        { ImportedFunctionCount: 1 }                 => Str.Get("Executable.Inspector.The1FunctionUsedFromIt"),
        var n                                        => Str.Format("Executable.Deps.FunctionsUsedCaptionFormat", n.ImportedFunctionCount),
    };

    /// <summary>The module of the walk named <paramref name="moduleName"/> — the one thing the diagram and the tree agree on — or null.</summary>
    public static DependencyNode? Find(DependencyGraph graph, string moduleName) =>
        Flatten(graph.Root).FirstOrDefault(n => string.Equals(n.Name, moduleName, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<DependencyNode> Flatten(DependencyNode node)
    {
        yield return node;
        foreach (var child in node.Children)
            foreach (var descendant in Flatten(child))
                yield return descendant;
    }
}
