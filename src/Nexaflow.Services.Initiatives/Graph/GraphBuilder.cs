using System;

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

using System.Xml;
using System.Xml.Linq;
using Nexaflow.IO.Common;
using Nexaflow.Services.Initiatives.Graph.Communities;
using Nexaflow.Services.Initiatives.Graph.Model;
using Nexaflow.Services.Initiatives.Graph.Store;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;
using Nexaflow.Syntax;

namespace Nexaflow.Services.Initiatives.Graph;

/// <summary>
/// Builds a <see cref="KnowledgeGraph"/> from a product's tree ⊕ its snaplinks ⊕ the code AST. This pass emits
/// the <b>structural</b>, extracted graph: product containment, snaplink links into code/docs, and file→type→
/// member containment + inheritance + imports (all confidence 1.0). Inferred cross-file edges (calls/references/
/// instantiates), hyperedges, and community detection are layered on by later passes.
/// </summary>
/// <remarks>
/// <see cref="Build"/> is a pure function of its inputs — it never reads the clock (the caller stamps
/// <see cref="GraphMetadata.GeneratedAt"/>), and it sorts its output, so identical inputs serialize identically.
/// Single-threaded, mirroring <c>SnaplinkValidator</c>.
/// </remarks>
public sealed class GraphBuilder
{
    private readonly ProductState _state;
    private readonly string _root;
    private readonly string _codeRoot;   // where source is read from — the working tree in a worktree, else _root
    private readonly GraphBuildOptions _opts;

    private readonly Dictionary<string, GraphNode> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Source, string Target, string Rel), GraphEdge> _edges = new();
    private readonly Dictionary<string, GraphHyperEdge> _hyperEdges = new(StringComparer.Ordinal);
    /// <summary>Each file's outline, once: shared by files extracted at the same time.</summary>
    private readonly Dictionary<string, CodeOutline?> _outlineCache = new(StringComparer.Ordinal);
    private readonly CodeRelationshipExtractor _relExtractor = new();
    private readonly List<(string RelPath, RawRef Ref)> _rawRefs = [];
    private readonly List<(string RelPath, RawSignature Sig)> _signatures = [];
    private readonly List<(string RelPath, RawAttribute Attr)> _attributes = [];
    private readonly List<(string RelPath, RawCall Call)> _calls = [];
    private readonly List<(string RelPath, RawFileRef Ref)> _fileRefs = [];
    private readonly List<(string TypeId, string Name, bool IsInterface, string Rel)> _bases = [];

    /// <summary>Which product nodes this pass may emit, or null for all of them. A partial rebuild still
    /// reads the whole tree — rolled-up status depends on descendants — but writes only what changed.</summary>
    private IReadOnlySet<string>? _only;

    /// <summary>Each node's subtree hash, stamped onto the product nodes so the next tree change can be
    /// narrowed to the branches that actually moved.</summary>
    private IReadOnlyDictionary<string, string>? _hashes;

    private readonly GraphCache _cache;   // reused across builds (in) + repopulated (out); never null internally

    /// <summary>
    /// Nodes, edges and hyperedges this builder was handed rather than made — the elements of a graph it was asked to
    /// change, and the nodes of contributions it reuses from a cache. Somebody else may be reading them, so none is ever
    /// written: <see cref="ForWriting(GraphNode)"/> copies one first and the copy takes its place.
    /// </summary>
    private readonly HashSet<object> _lent = new(ReferenceEqualityComparer.Instance);

    /// <summary>The copy each lent node was replaced by, for a caller still holding the original.</summary>
    private readonly Dictionary<GraphNode, GraphNode> _copiesOf = new(ReferenceEqualityComparer.Instance);

    /// <summary>What each file this builder read looked like while it was read — the only stamps a build may record.</summary>
    private readonly Dictionary<string, FileStamp> _stampedReads = new(StringComparer.Ordinal);

    /// <summary>The files a relink is confined to — null in a build, which covers every file.</summary>
    private IReadOnlySet<string>? _scope;

    private bool InScope(string rel) => _scope is null || _scope.Contains(rel);

    private GraphBuilder(ProductState state, string root, GraphBuildOptions opts, GraphCache? cache)
    {
        _state = state;
        _root = root;
        // Source comes from CodeRoot when set (a linked worktree), else the product root. Repo-relative paths
        // are computed against the same root, so node ids match the main checkout's regardless.
        _codeRoot = string.IsNullOrEmpty(opts.CodeRoot) ? root : opts.CodeRoot!;
        _opts = opts;
        // Reuse the cache only when incremental AND the extractor schema still matches; otherwise start clean
        // (a schema bump forces every file to be re-parsed). A null/mismatched cache means a full first scan.
        _cache = opts.Incremental && cache is { } c && c.SchemaVersion == GraphSchema.Version
            ? c
            : new GraphCache { SchemaVersion = GraphSchema.Version };
    }

    public static KnowledgeGraph Build(ProductState state, string productRoot, GraphBuildOptions options) =>
        BuildWithCache(state, productRoot, options, null).Graph;

    /// <summary>
    /// Re-reads ONE file and merges its declarations into an already-built graph, in place.
    /// <para>
    /// A whole-repo build costs about a minute and a half — almost all of it walking four thousand files to
    /// discover that they have not changed. Parsing one file costs milliseconds, and the cache is already
    /// per-file and content-hashed, so a caller that knows which file it just touched can keep the graph
    /// honest for the price of the parse. That is what stops "the graph might be stale" being a thing anyone
    /// has to reason about.
    /// </para>
    /// <para>
    /// What this refreshes is the file's own declarations and its structural edges — which is what addressing
    /// a declaration needs. It does NOT re-run the global passes (inheritance and call resolution, community
    /// detection), so a cross-file inferred edge involving this file can still be one build behind. Those are
    /// discovery aids; nothing in an edit depends on them.
    /// </para>
    /// </summary>
    /// <returns>True when the file had changed and the graph was updated.</returns>
    public static bool RefreshFile(KnowledgeGraph graph, GraphCache cache, string productRoot,
                                   string relPath, string? codeRoot = null) =>
        RefreshFiles(graph, cache, productRoot, [relPath], codeRoot).Count > 0;

    /// <summary>
    /// <see cref="RefreshFile"/> for many files: each is read and extracted as that one is, and what they contributed is
    /// pruned and the fresh contributions merged in one pass over the graph. File by file, every re-read walked every node
    /// and edge, and an upgraded extractor re-reading a whole tree took longer than anyone waits for an answer. Returns the
    /// files whose contribution changed; nothing is touched when <paramref name="cancellation"/> fires first.
    /// <para>
    /// Changes <paramref name="graph"/>'s collections and <paramref name="cache"/>'s file table, never an element of
    /// either — so a fork of a graph somebody is reading (<see cref="KnowledgeGraph.Fork"/>) is safe to hand in.
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> RefreshFiles(KnowledgeGraph graph, GraphCache cache, string productRoot,
                                                     IReadOnlyCollection<string> relPaths, string? codeRoot = null,
                                                     CancellationToken cancellation = default) =>
        Refresh(graph, cache, productRoot, relPaths, codeRoot, null, cancellation);

    /// <summary>
    /// <see cref="RefreshFiles(KnowledgeGraph, GraphCache, string, IReadOnlyCollection{string}, string?, CancellationToken)"/>
    /// over a whole snapshot, recording in its <see cref="GraphSnapshot.Files"/> what every file it read looked like as it
    /// was read — whether or not its content had changed. That is the one moment a stamp is true: a file that moved
    /// under the read has its stamp dropped, so it is read again rather than vouched for. <paramref name="progress"/> is
    /// told after each file is read, which is where the time goes.
    /// </summary>
    public static IReadOnlyList<string> RefreshFiles(GraphSnapshot snapshot, string productRoot, IReadOnlyCollection<string> relPaths,
                                                     string? codeRoot = null, CancellationToken cancellation = default,
                                                     Action<int, int>? progress = null) =>
        Refresh(snapshot.Graph, snapshot.Cache, productRoot, relPaths, codeRoot, snapshot.Files, cancellation, progress);

    private static IReadOnlyList<string> Refresh(KnowledgeGraph graph, GraphCache cache, string productRoot,
                                                 IReadOnlyCollection<string> relPaths, string? codeRoot,
    IDictionary<string, FileStamp>? stamps, CancellationToken cancellation,
                                             Action<int, int>? progress = null)
    {
        var builder = new GraphBuilder(new ProductState(), productRoot,
                                       new GraphBuildOptions { CodeRoot = codeRoot, Incremental = true }, cache);

        var described = graph.Nodes.Select(n => n.Source).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var fresh     = new Dictionary<string, FileContribution>(StringComparer.Ordinal);

        var done = 0;
        foreach (var relPath in relPaths)
        {
            cancellation.ThrowIfCancellationRequested();
            progress?.Invoke(done++, relPaths.Count);
            var full = Path.Combine(builder._codeRoot, relPath.Replace('/', Path.DirectorySeparatorChar));

            // A file that is not here is NOT evidence that it should leave the graph. the graph is shared with
            // every worktree, and a branch that runs `graph build` publishes its own files into it — so a file
            // absent from this tree is just as likely to be another branch's work in progress as it is to be
            // deleted. Pruning on that guess would quietly destroy a parallel session's contribution, which is
            // far worse than carrying a node that is one build out of date. A full `graph build` reconciles
            // deletions properly, because it knows what the whole tree contains rather than one path.
            if (ReadStamped(full, out var stamp) is not { } text) continue;

            var hash = Hashing.Md5(text);
            if (stamps is not null)
            {
                if (stamp.IsKnown) stamps[relPath] = stamp with { Hash = hash };
                else stamps.Remove(relPath);
            }
            if (cache.Files.TryGetValue(relPath, out var cached) && cached.Hash == hash && described.Contains(relPath))
                continue;                                        // already describes this exact content

            fresh[relPath] = builder.ExtractContribution(relPath, full, text, hash);
        }
        if (fresh.Count == 0) return [];

        // Everything these files declared, out, and what they declare now, in — Node.Source exists for exactly this — in
        // path order, so the graph does not depend on the order it was asked in.
        var changed = fresh.Keys.Order(StringComparer.Ordinal).ToList();
        var before  = graph.Nodes.Where(n => n.Source is { } source && fresh.ContainsKey(source)).ToList();
        var held    = before.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        graph.Nodes.RemoveAll(n => n.Source is { } source && fresh.ContainsKey(source));

        var known = new HashSet<string>(graph.Nodes.Select(n => n.Id), StringComparer.Ordinal);
        foreach (var relPath in changed)
        {
            cache.Files[relPath] = fresh[relPath];
            foreach (var node in fresh[relPath].Nodes) if (known.Add(node.Id)) graph.Nodes.Add(node);
        }

        // What to link again: the files that changed; every file with an edge into something they no longer declare, which
        // every edge and hyperedge can say, since each names the file that asserted it; and every file that names something
        // they began or stopped declaring - a use that found nothing, or found two, until now. Nothing else can have moved.
        var gone   = before.Where(n => !known.Contains(n.Id)).ToList();
        var goneId = gone.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var relink = new HashSet<string>(changed, StringComparer.Ordinal);
        if (goneId.Count > 0)
        {
            foreach (var edge in graph.Edges)
                if (edge.ProvenanceFile is { } file && goneId.Contains(edge.Target)) relink.Add(file);
            foreach (var hyper in graph.HyperEdges)
                if (hyper.ProvenanceFile is { } file && hyper.Endpoints.Any(p => goneId.Contains(p.Node))) relink.Add(file);
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in gone.Concat(changed.SelectMany(rel => fresh[rel].Nodes).Where(n => !held.Contains(n.Id))))
        {
            names.Add(node.Label);
            if (node.Label.EndsWith("Attribute", StringComparison.Ordinal)) names.Add(node.Label[..^"Attribute".Length]);
        }
        if (names.Count > 0)
            foreach (var (relPath, contribution) in cache.Files)
                if (!relink.Contains(relPath) && NamesUsed(contribution).Any(names.Contains)) relink.Add(relPath);

        graph.Edges.RemoveAll(e => e.ProvenanceFile is { } file && relink.Contains(file));
        graph.HyperEdges.RemoveAll(h => h.ProvenanceFile is { } file && relink.Contains(file));
        foreach (var relPath in relink.Order(StringComparer.Ordinal))
            if (cache.Files.TryGetValue(relPath, out var contribution)) graph.Edges.AddRange(contribution.Edges);

        Relink(graph, cache, productRoot, codeRoot, relink);

        graph.Metadata.NodeCount      = graph.Nodes.Count;
        graph.Metadata.EdgeCount      = graph.Edges.Count;
        graph.Metadata.HyperEdgeCount = graph.HyperEdges.Count;
        return changed;
    }

    /// <summary>
    /// A file's text, and what its directory entry said while it was read: unknown (<c>default</c>) when the entry moved
    /// between the two looks, so text that may be torn — a save landing mid-read — is never recorded as current.
    /// </summary>
    private static string? ReadStamped(string full, out FileStamp stamp)
    {
        stamp = default;
        var before = StatOf(full);
        var text   = SnaplinkTargets.ReadText(full);
        if (text is null || before is not { } was) return text;

        if (StatOf(full) is { } now && now == was) stamp = new FileStamp(string.Empty, now.Length, now.Modified);
        return text;
    }

    private static (long Length, DateTime Modified)? StatOf(string full)
    {
        try
        {
            var info = new FileInfo(full);
            return info.Exists ? (info.Length, info.LastWriteTimeUtc) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Every name a file uses to reach past itself — the names the linking passes look up.</summary>
    private static IEnumerable<string> NamesUsed(FileContribution c) =>
        c.Refs.Select(r => r.Name)
         .Concat(c.Bases.Select(b => b.Name))
         .Concat(c.Attributes.Select(a => a.AttrName))
         .Concat(c.Calls.SelectMany(call => call.NewArgTypes.Prepend(call.Callee)))
         .Concat(c.Signatures.SelectMany(s => s.ParamTypes.Prepend(s.ReturnType ?? "")))
         .Concat(c.FileRefs.Select(f => f.Token[(f.Token.LastIndexOf('/') + 1)..]));

    /// <summary>
    /// The cross-file edges of <paramref name="files"/> — what they call, construct, mention, inherit, bind to and pair with —
    /// worked out by the same passes a build runs, over every declaration the graph holds. A refresh without this kept a
    /// file's own declarations and lost everything that linked them to the rest: `callers` stopped finding a file's calls
    /// the moment it was edited, until the next full build.
    /// </summary>
    private static void Relink(KnowledgeGraph graph, GraphCache cache, string productRoot, string? codeRoot,
                               IReadOnlySet<string> files)
    {
        var builder = new GraphBuilder(new ProductState(), productRoot,
                                       new GraphBuildOptions { CodeRoot = codeRoot, Incremental = true }, cache) { _scope = files };

        foreach (var node in graph.Nodes)
            if (builder._nodes.TryAdd(node.Id, node)) builder._lent.Add(node);
        foreach (var relPath in files.Order(StringComparer.Ordinal))
            if (cache.Files.TryGetValue(relPath, out var contribution)) builder.ApplyLinks(relPath, contribution);

        foreach (var phase in new Action[]
                 {
                     builder.ResolveBases, builder.BuildStructuredLayer, builder.ResolveXamlPairing, builder.ResolveReferences,
                     builder.ResolveXamlBindings, builder.ResolveFileMentions,
                 })
            phase();

        // New nodes only - an external a file names may already be there, named by another. Every edge and hyperedge is new:
        // each starts in the file that asserts it, and what these files asserted before was pruned.
        // A node these passes added to took the place of the one the graph holds, which is left as it was for its readers.
        if (builder._copiesOf.Count > 0)
            for (var i = 0; i < graph.Nodes.Count; i++)
                if (builder._copiesOf.TryGetValue(graph.Nodes[i], out var copy)) graph.Nodes[i] = copy;

        var nodes = graph.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        graph.Nodes.AddRange(builder._nodes.Values.Where(n => nodes.Add(n.Id)));
        graph.Edges.AddRange(builder._edges.Values);
        graph.HyperEdges.AddRange(builder._hyperEdges.Values);
    }

    /// <summary>
    /// Drops a file from the graph entirely — for a file this tree knows is gone.
    /// <para>
    /// Two things make that knowledge safe: a graph that belongs to one working tree, or a caller that took the file
    /// away itself, as a `graph edit delete` does. Neither holds for a file that is merely absent from a shared graph's
    /// tree — it is as likely to be another branch's work in progress, and forgetting it would delete a parallel
    /// session's published work. That is why <see cref="RefreshFile"/> will not do this on an absence alone.
    /// </para>
    /// </summary>
    /// <returns>True when the graph or its cache actually held something for it.</returns>
    public static bool ForgetFile(KnowledgeGraph graph, GraphCache cache, string relPath)
    {
        var had = graph.Nodes.Any(n => string.Equals(n.Source, relPath, StringComparison.Ordinal))
               || cache.Files.ContainsKey(relPath);
        Prune(graph, cache, relPath);
        return had;
    }

    /// <summary><see cref="ForgetFile(KnowledgeGraph, GraphCache, string)"/> over a whole snapshot, its stamp going with it.</summary>
    public static bool ForgetFile(GraphSnapshot snapshot, string relPath)
    {
        var had = ForgetFile(snapshot.Graph, snapshot.Cache, relPath);
        return snapshot.Files.Remove(relPath) || had;
    }

    /// <summary>
    /// Re-derives the product half of an existing graph from the authored tree, in place.
    /// <para>
    /// The archive holds two layers: what the tree says and what the code says. Only the code half was ever
    /// checked for drift, so editing a node's title or moving a snaplink left the graph describing a product
    /// that had moved on — invisibly, until someone ran a full build. This exists because that half is cheap to
    /// redo: both passes are in-memory walks of the tree with no file read and no parse, so noticing the tree
    /// changed and acting on it costs milliseconds, where noticing a source file changed costs a parse.
    /// </para>
    /// <para>
    /// Everything the tree contributed is dropped, by provenance, so a node it no longer declares leaves the
    /// graph rather than lingering as an orphan. Code nodes are seeded back untouched: snaplinks resolve against
    /// them by id, and they are the expensive half nobody wants rebuilt for a title change.
    /// </para>
    /// </summary>
    public static void RebuildProductLayer(KnowledgeGraph graph, ProductState state, string productRoot)
    {
        var builder = new GraphBuilder(state, productRoot, new GraphBuildOptions { Incremental = true }, null);

        foreach (var node in graph.Nodes)
            if (node.Source != "product") builder.Lend(node);

        foreach (var edge in graph.Edges)
            if (edge.ProvenanceFile != "product") builder.Lend(edge);

        builder.BuildProductLayer();
        builder.BuildSnaplinkLayer();

        graph.Nodes = [.. builder._nodes.Values.OrderBy(n => n.Id, StringComparer.Ordinal)];
        graph.Edges = [.. builder._edges.Values
                                        .OrderBy(e => e.Source, StringComparer.Ordinal)
                                        .ThenBy(e => e.Relationship, StringComparer.Ordinal)
                                        .ThenBy(e => e.Target, StringComparer.Ordinal)];

        graph.Metadata.ProductName = state.Product?.Product;
        graph.Metadata.NodeCount   = graph.Nodes.Count;
        graph.Metadata.EdgeCount   = graph.Edges.Count;
    }

    /// <summary>
    /// Brings the product half of an existing graph back in line with the tree, touching only the branches that
    /// actually moved.
    /// <para>
    /// Every product node carries the hash of itself and everything beneath it, so the walk stops the moment a
    /// subtree agrees with the tree as loaded: an edit to one node re-emits its ancestor path and nothing else.
    /// That is the difference between seconds and nothing measurable, and it is why the hash folds children in
    /// rather than describing a node alone — a status roll-up depends on descendants, so an ancestor whose
    /// rolled-up status changed must be reachable by the same comparison that found the leaf.
    /// </para>
    /// <para>
    /// The whole tree is still read, because rolled-up status is a function of the whole tree; only the
    /// <i>emitting</i> is narrowed. Returns whether anything changed, so a caller with nothing to do writes
    /// nothing.
    /// </para>
    /// </summary>
    public static bool ApplyTreeDelta(KnowledgeGraph graph, ProductState state, string productRoot)
    {
        var fresh = ProductTreeHash.Compute(state);

        var stamped = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var n in graph.Nodes)
            if (n.Source == "product" && n.Metadata is { } m
                && m.TryGetValue(ProductTreeHash.MetadataKey, out var h)) stamped[n.Id] = h;

        var touched = new HashSet<string>(StringComparer.Ordinal);
        void Visit(string id)
        {
            // The subtree agrees, so nothing under it can have moved: this is the comparison that makes the
            // walk proportional to the edit instead of to the tree.
            if (stamped.TryGetValue("product:" + id, out var was)
                && fresh.TryGetValue(id, out var now) && was == now) return;

            if (!touched.Add(id)) return;
            if (state.Nodes.TryGetValue(id, out var node))
                foreach (var child in node.Children) Visit(child);
        }

        foreach (var id in state.Nodes.Keys) Visit(id);

        // Product nodes the tree no longer declares. Left behind they become orphans that queries still find.
        var gone = new List<string>();
        foreach (var id in stamped.Keys)
            if (id != "product:@root" && !state.Nodes.ContainsKey(id["product:".Length..])) gone.Add(id);

        if (touched.Count == 0 && gone.Count == 0) return false;

        var rewrite = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in touched) rewrite.Add("product:" + id);
        foreach (var id in gone) rewrite.Add(id);
        rewrite.Add("product:@root");   // a forest gaining or losing a root changes the synthetic one

        graph.Nodes.RemoveAll(n => n.Source == "product" && rewrite.Contains(n.Id));
        graph.Edges.RemoveAll(e => e.ProvenanceFile == "product" && rewrite.Contains(e.Source));

        var builder = new GraphBuilder(state, productRoot, new GraphBuildOptions { Incremental = true }, null)
        {
            _only   = touched,
            _hashes = fresh,
        };

        foreach (var node in graph.Nodes) builder.Lend(node);
        foreach (var edge in graph.Edges) builder.Lend(edge);

        builder.BuildProductLayer();
        builder.BuildSnaplinkLayer();

        graph.Nodes = [.. builder._nodes.Values.OrderBy(n => n.Id, StringComparer.Ordinal)];
        graph.Edges = [.. builder._edges.Values
                                        .OrderBy(e => e.Source, StringComparer.Ordinal)
                                        .ThenBy(e => e.Relationship, StringComparer.Ordinal)
                                        .ThenBy(e => e.Target, StringComparer.Ordinal)];

        graph.Metadata.ProductName = state.Product?.Product;
        graph.Metadata.NodeCount   = graph.Nodes.Count;
        graph.Metadata.EdgeCount   = graph.Edges.Count;
        return true;
    }

    /// <summary>Removes everything one file contributed, so its fresh contribution can replace it.</summary>
    private static void Prune(KnowledgeGraph graph, GraphCache cache, string relPath)
    {
        graph.Nodes.RemoveAll(n => string.Equals(n.Source, relPath, StringComparison.Ordinal));
        graph.Edges.RemoveAll(e => string.Equals(e.ProvenanceFile, relPath, StringComparison.Ordinal));
        cache.Files.Remove(relPath);

        graph.Metadata.NodeCount = graph.Nodes.Count;
        graph.Metadata.EdgeCount = graph.Edges.Count;
    }

    /// <summary>Builds the graph, reusing <paramref name="cache"/> for unchanged files and returning the updated
    /// cache to persist. The returned graph is byte-identical whether built fresh or from a warm cache.</summary>
    public static (KnowledgeGraph Graph, GraphCache Cache) BuildWithCache(
        ProductState state, string productRoot, GraphBuildOptions options, GraphCache? cache)
    {
        var built = BuildSnapshot(state, productRoot, options, cache);
        return (built.Graph, built.Cache);
    }

    /// <summary>
    /// Builds the graph as a snapshot: the graph, the cache to persist, and a stamp for every file the build read, taken
    /// as it read it. The returned graph is byte-identical whether built fresh or from a warm cache.
    /// <para>
    /// <paramref name="cache"/> is left as it was — the build works on a fork of it, and the contributions it reuses are
    /// lent, so a cache that belongs to a graph somebody is reading can be handed straight in.
    /// </para>
    /// </summary>
    public static GraphSnapshot BuildSnapshot(ProductState state, string productRoot, GraphBuildOptions options, GraphCache? cache)
    {
        var builder = new GraphBuilder(state, productRoot, options, cache?.Fork());
        var graph   = builder.BuildInternal();

        var files = new Dictionary<string, FileStamp>(StringComparer.Ordinal);
        foreach (var rel in builder._cache.Files.Keys)
            if (builder._stampedReads.TryGetValue(rel, out var stamp)) files[rel] = stamp;
        return new GraphSnapshot { Graph = graph, Cache = builder._cache, Files = files };
    }

    private KnowledgeGraph BuildInternal()
    {
        // Stamped on the way through, so the next tree change can be narrowed to the branches that
        // moved. A build that skipped this would leave the first delta with nothing to compare.
        _hashes = ProductTreeHash.Compute(_state);

        foreach (var phase in new Action[]
                 {
                     BuildProductLayer, BuildSnaplinkLayer, BuildCodeLayer, ResolveBases, BuildStructuredLayer, BuildAssetLayer,
                     ResolveXamlPairing, ResolveReferences, ResolveXamlBindings, ResolveFileMentions,
                 })
        {
            _opts.Cancellation.ThrowIfCancellationRequested();
            phase();
        }
        _opts.Cancellation.ThrowIfCancellationRequested();

        var graph = new KnowledgeGraph
        {
            Nodes = _nodes.Values.OrderBy(n => n.Id, StringComparer.Ordinal).ToList(),
            Edges = _edges.Values
                          .OrderBy(e => e.Source, StringComparer.Ordinal)
                          .ThenBy(e => e.Relationship, StringComparer.Ordinal)
                          .ThenBy(e => e.Target, StringComparer.Ordinal)
                          .ToList(),
            HyperEdges = _hyperEdges.Values
                          .OrderBy(h => h.Relationship, StringComparer.Ordinal)
                          .ThenBy(h => h.Endpoints.Count > 0 ? h.Endpoints[0].Node : string.Empty, StringComparer.Ordinal)
                          .ThenBy(h => string.Join(",", h.Endpoints.Select(p => p.Node)), StringComparer.Ordinal)
                          .ToList(),
        };

        // Phase E — communities (Louvain + component split) → node.Community.
        var communities = CommunityDetector.Detect(graph);
        for (var i = 0; i < graph.Nodes.Count; i++)
            if (communities.TryGetValue(graph.Nodes[i].Id, out var community) && graph.Nodes[i].Community != community)
                (graph.Nodes[i] = ForWriting(graph.Nodes[i])).Community = community;

        graph.Metadata.NodeCount = graph.Nodes.Count;
        graph.Metadata.CommunityCount = communities.Count > 0 ? communities.Values.Max() + 1 : 0;
        graph.Metadata.EdgeCount = graph.Edges.Count;
        graph.Metadata.HyperEdgeCount = graph.HyperEdges.Count;
        graph.Metadata.Scope = _opts.Scope == GraphScope.WholeRepo ? "whole_repo" : "product_anchored";
        graph.Metadata.ProductName = _state.Product?.Product;
        graph.Metadata.GeneratedAt = _opts.GeneratedAt;
        graph.Metadata.SchemaVersion = GraphSchema.Version;
        return graph;
    }

    // ── Phase A — product tree ─────────────────────────────────────────────────────────────────────
    private void BuildProductLayer()
    {
        foreach (var (id, node) in _state.Nodes)
        {
            if (_only is not null && !_only.Contains(id)) continue;

            var n = Node("product:" + id, NodeType.Product, string.IsNullOrEmpty(node.Title) ? id : node.Title, source: "product");
            Meta(n, "node_id", id);
            if (_hashes is not null && _hashes.TryGetValue(id, out var subtree))
                Meta(n, ProductTreeHash.MetadataKey, subtree);
            Meta(n, "status", ProductAggregator.EffectiveStatus(_state, id).ToString().ToLowerInvariant());
            if (!string.IsNullOrEmpty(node.Description)) Meta(n, "description", node.Description!);
        }

        foreach (var (id, node) in _state.Nodes)
            foreach (var child in node.Children)
                if (_state.Nodes.ContainsKey(child) && (_only is null || _only.Contains(id)))
                    Edge("product:" + id, "product:" + child, EdgeRelationship.Contains, provenance: "product");

        // A single central start point: when the tree is a forest (several top-level nodes), add a synthetic
        // super-root that contains them, so the viewer has one node to centre on.
        var roots = ProductAggregator.Roots(_state).ToList();
        if (roots.Count > 1)
        {
            const string superId = "product:@root";
            var sn = Node(superId, NodeType.Product, _state.Product?.Product ?? "Product", source: "product");
            Meta(sn, "node_id", "@root");
            Meta(sn, "status", "should");
            foreach (var r in roots)
                Edge(superId, "product:" + r, EdgeRelationship.Contains, provenance: "product");
        }
    }

    // ── Phase B — snaplinks (product → code/doc/url) ─────────────────────────────────────────────────
    private void BuildSnaplinkLayer()
    {
        foreach (var (id, node) in _state.Nodes)
        {
            if (_only is not null && !_only.Contains(id)) continue;

            _opts.Cancellation.ThrowIfCancellationRequested();
            var productId = "product:" + id;
            if (node.Snaplinks is { } sl)
                foreach (var link in sl) LinkSnaplink(productId, link, concernTag: null);
            if (node.Concerns is { } cs)
                foreach (var c in cs)
                    if (c.Snaplinks is { } csl)
                        foreach (var link in csl) LinkSnaplink(productId, link, c.Tag);
        }
    }

    private void LinkSnaplink(string productId, Snaplink link, string? concernTag)
    {
        var rel = RelFor(link, concernTag);

        if (link.Type == "url")
        {
            if (string.IsNullOrWhiteSpace(link.Target)) return;
            var ext = "external:" + link.Target;
            Node(ext, NodeType.External, link.Target!, confidence: GraphConfidence.Speculative);
            Edge(productId, ext, EdgeRelationship.References, provenance: "product");
            return;
        }

        if (string.IsNullOrWhiteSpace(link.Doc)) return;
        var relPath = link.Doc!.Replace('\\', '/');
        // Resolve the snaplinked file from the code root (the branch's copy in a worktree) so it matches the
        // nodes the code layer builds and resolves even for files not yet in the main checkout.
        var full = Path.Combine(_codeRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
        Node("file:" + relPath, NodeType.File, Path.GetFileName(relPath), file: relPath, language: TreeSitterLanguages.ForFile(relPath), source: relPath);

        var target = "file:" + relPath;
        if (!string.IsNullOrEmpty(link.Class) || !string.IsNullOrEmpty(link.Method) || !string.IsNullOrEmpty(link.Ast))
            target = ResolveCodeNode(relPath, full, link) ?? target;

        Edge(productId, target, rel, provenance: "product");
    }

    private static string RelFor(Snaplink link, string? concernTag)
    {
        if (concernTag is not null)
        {
            var t = concernTag.ToLowerInvariant();
            return t switch
            {
                "tests" => EdgeRelationship.Tests,
                "docs" or "documentation" => EdgeRelationship.Documents,
                _ => t,   // raw concern tag as the relationship
            };
        }
        return link.Type == "markdown" ? EdgeRelationship.Documents : EdgeRelationship.References;
    }

    /// <summary>Resolves a code snaplink to the specific type/member node (creating it + its containment), or null.</summary>
    private string? ResolveCodeNode(string relPath, string fullPath, Snaplink link)
    {
        var outline = OutlineFor(relPath, fullPath);
        if (outline is null) return null;

        var (type, member) = FindTarget(outline, link);
        if (type is null) return null;

        var lang = TreeSitterLanguages.ForFile(relPath);
        var typeId = "code:" + relPath + "#" + type.AstPath;
        AddCodeNode(typeId, NodeType.Type, type.Name, relPath, lang, type.Kind.ToString(), type.Line, type.EndLine, type.AstPath, type.Visibility);
        Edge("file:" + relPath, typeId, EdgeRelationship.Contains, provenance: relPath);

        if (member is null) return typeId;

        var memberId = "code:" + relPath + "#" + member.AstPath;
        AddCodeNode(memberId, NodeType.Member, member.Name, relPath, lang, member.Kind.ToString(), member.Line, member.EndLine, member.AstPath, member.Visibility);
        Edge(typeId, memberId, EdgeRelationship.Contains, provenance: relPath);
        return memberId;
    }

    private static (OutlineType? Type, OutlineMember? Member) FindTarget(CodeOutline outline, Snaplink link)
    {
        if (!string.IsNullOrEmpty(link.Ast))
        {
            foreach (var t in outline.Types)
            {
                if (t.AstPath == link.Ast) return (t, null);
                var m = t.Members.FirstOrDefault(mm => mm.AstPath == link.Ast);
                if (m is not null) return (t, m);
            }
        }
        if (!string.IsNullOrEmpty(link.Class))
        {
            var type = outline.Types.FirstOrDefault(t => t.Name == link.Class);
            if (type is null) return (null, null);
            if (string.IsNullOrEmpty(link.Method)) return (type, null);
            return (type, type.Members.FirstOrDefault(mm => mm.Name == link.Method));
        }
        return (null, null);
    }

    // ── Phase C — code AST (whole repo): files, types, members, inheritance, imports ─────────────────
    // Incremental: each file's extraction is cached by content hash, so an unchanged file is never re-parsed. The
    // global inheritance resolution below (and Phase D) still run over every file's contribution, cached or fresh —
    // that's what lets a change in one file re-point an edge asserted by another.
    private void BuildCodeLayer()
    {
        if (_opts.Scope != GraphScope.WholeRepo) return;   // product-anchored scoping is a later pass

        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Listed rather than streamed, only so that progress can say how far through it is. A caller watching a
        // repo walk wants "2,100 of 6,204" and not a spinner: the two answer different questions, and the one a
        // person actually asks is whether it is worth waiting for.
        var files = RepoFiles.EnumerateSource(_codeRoot, _opts.MaxFiles).ToList();
        var done  = 0;

        foreach (var full in files)
        {
            _opts.Cancellation.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(_codeRoot, full).Replace('\\', '/');
            seen.Add(rel);
            ApplyContribution(rel, GetContribution(rel, full));
            _opts.Progress?.Invoke(++done, files.Count);
        }

        // Prune cache entries for files that no longer exist (deleted / renamed away).
        foreach (var stale in _cache.Files.Keys.Where(k => !seen.Contains(k)).ToList())
            _cache.Files.Remove(stale);
    }

    /// <summary>Inheritance, resolved against the global type-name index: a unique match is a real edge, else external.</summary>
    private void ResolveBases()
    {
        var typesByName = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var n in _nodes.Values)
            if (n.Type == NodeType.Type)
            {
                if (!typesByName.TryGetValue(n.Label, out var list)) typesByName[n.Label] = list = [];
                list.Add(n.Id);
            }

        foreach (var (typeId, name, isInterface, rel) in _bases)
        {
            var relKind = isInterface ? EdgeRelationship.Implements : EdgeRelationship.Extends;
            if (typesByName.TryGetValue(name, out var ids) && ids.Count == 1)
                Edge(typeId, ids[0], relKind, provenance: rel);
            else
            {
                var ext = "external:" + name;
                Node(ext, NodeType.External, name, confidence: GraphConfidence.Speculative);
                Edge(typeId, ext, relKind, provenance: rel);
            }
        }
    }

    /// <summary>The file's contribution — reused from the cache on a content-hash hit, else freshly extracted (and
    /// cached). An unreadable/binary file yields just its file node (no parse, not cached — re-emitting it is free).</summary>
    private FileContribution GetContribution(string rel, string full)
    {
        var text = ReadStamped(full, out var stamp);
        if (text is null)
        {
            // Absent, binary, or past the read cap. Say which of those it is rather than leaving a node that
            // is silently emptier than its neighbours: a 31 MB generated parser table and a corrupt file look
            // identical here otherwise, and only one of them is a problem.
            var bare = BareFileNode(rel);
            (bare.Metadata ??= new())["unread"] = RepoFiles.IsGenerated(full) ? "generated" : "too-large-or-binary";
            if (RepoFiles.IsGenerated(full)) bare.Metadata["generated"] = "true";
            return new FileContribution { Nodes = { bare } };
        }

        var hash = Hashing.Md5(text);
        if (stamp.IsKnown) _stampedReads[rel] = stamp with { Hash = hash };

        // Reused, so lent: the cache it came from may be a graph's that somebody is reading, and its nodes are that graph's.
        if (_cache.Files.TryGetValue(rel, out var cached) && cached.Hash == hash)
        {
            foreach (var node in cached.Nodes) _lent.Add(node);
            return cached;
        }

        var fresh = ExtractContribution(rel, full, text, hash);
        _cache.Files[rel] = fresh;
        return fresh;
    }

    private GraphNode BareFileNode(string rel) => new()
    {
        Id = "file:" + rel,
        Type = NodeType.File,
        Label = Path.GetFileName(rel),
        FilePath = rel,
        Language = TreeSitterLanguages.ForFile(rel),
        Source = rel,
    };

    /// <summary>Parses one file into an isolated, cacheable contribution: its file/type/member nodes + <c>contains</c>
    /// + resolved <c>imports</c>, plus the unresolved bases and raw relation sites the global passes consume. Builds
    /// into local dictionaries (never the shared graph) so the result can be serialized and replayed verbatim.</summary>
    private FileContribution ExtractContribution(string rel, string full, string text, string hash)
    {
        var lang = TreeSitterLanguages.ForFile(rel);
        var c = new FileContribution { Hash = hash };
        var nodes = new Dictionary<string, GraphNode>(StringComparer.Ordinal);
        var edges = new Dictionary<(string, string, string), GraphEdge>();

        GraphNode Local(string id, string type, string label, string? file, string? language)
        {
            if (nodes.TryGetValue(id, out var ex)) return ex;
            var n = new GraphNode { Id = id, Type = type, Label = label, FilePath = file, Language = language, Source = file };
            nodes[id] = n;
            return n;
        }
        void CodeNode(string id, string type, string label, string kind, int line, int endLine, string ast,
                      OutlineVisibility visibility)
        {
            var n = Local(id, type, label, rel, lang);
            (n.Metadata ??= new())["kind"] = kind.ToLowerInvariant();
            n.Metadata["line"] = line.ToString();
            // The parser knows where the declaration stops; recording it here is what saves every reader from
            // re-deriving it by counting braces. Absent (0) when the extractor had no end for this node.
            if (endLine > 0) n.Metadata["endLine"] = endLine.ToString();
            n.Metadata["ast"] = ast;
            // The outline has always known this and the graph used to drop it, so "what is the public surface
            // of X" had no answer short of re-parsing. Only C# populates it meaningfully today; other grammars
            // fall back to the record's public default rather than claiming a modifier the language lacks.
            n.Metadata["visibility"] = visibility.ToString().ToLowerInvariant();
        }
        void LocalEdge(string s, string t, string relationship)
        {
            if (s != t) edges.TryAdd((s, t, relationship), new GraphEdge { Source = s, Target = t, Relationship = relationship, ProvenanceFile = rel });
        }

        var fileId = "file:" + rel;
        var fileNode = Local(fileId, NodeType.File, Path.GetFileName(rel), rel, lang);
        // How big a file is turns out to be one of the questions most often asked of the graph — "what are the
        // biggest files", "does this one carry too much" — and until this was recorded the only way to answer
        // was to leave the graph and count lines on disk, which is exactly the fallback the discovery rule
        // exists to prevent. The text is already in hand here for the hash and the outline, so it is free.
        (fileNode.Metadata ??= new())["lines"] = (text.AsSpan().Count('\n') + 1).ToString();

        // A generated file is located, sized and labelled, and then left alone. Expanding one is all cost:
        // a tree-sitter parser.c would contribute thousands of table entries nobody will ever query, and the
        // hand-written scanner.c beside it stays fully parsed because the test is the file, not the language.
        if (RepoFiles.IsGenerated(full))
        {
            fileNode.Metadata["generated"] = "true";
            c.Nodes = [.. nodes.Values];
            c.Edges = [.. edges.Values];
            return c;
        }

        var outline = OutlineFor(rel, full, text);
        if (outline is not null)
        {
            if (lang == "c-sharp")
            {
                var relations = _relExtractor.Extract(lang, text, Path.GetDirectoryName(full));
                c.Refs = [.. relations.Refs];
                c.Signatures = [.. relations.Signatures];
                c.Attributes = [.. relations.Attributes];
                c.Calls = [.. relations.Calls];
                c.FileRefs = [.. relations.FileRefs];
            }

            foreach (var imp in outline.Imports)
                if (!string.IsNullOrEmpty(imp.ResolvedPath) && ToRel(imp.ResolvedPath!) is { } impRel)
                {
                    var impId = "file:" + impRel;
                    Local(impId, NodeType.File, Path.GetFileName(impRel), impRel, TreeSitterLanguages.ForFile(impRel));
                    LocalEdge(fileId, impId, EdgeRelationship.Imports);
                }

            foreach (var t in outline.Types)
            {
                var typeId = "code:" + rel + "#" + t.AstPath;
                CodeNode(typeId, NodeType.Type, t.Name, t.Kind.ToString(), t.Line, t.EndLine, t.AstPath, t.Visibility);
                LocalEdge(fileId, typeId, EdgeRelationship.Contains);
                foreach (var b in t.Bases) c.Bases.Add(new CachedBase { TypeId = typeId, Name = b.Name, IsInterface = b.IsInterface });

                if (_opts.IncludeMembers)
                    foreach (var m in t.Members)
                    {
                        var memberId = "code:" + rel + "#" + m.AstPath;
                        CodeNode(memberId, NodeType.Member, m.Name, m.Kind.ToString(), m.Line, m.EndLine, m.AstPath, m.Visibility);
                        LocalEdge(typeId, memberId, EdgeRelationship.Contains);
                    }
            }
        }

        c.Nodes = [.. nodes.Values];
        c.Edges = [.. edges.Values];
        return c;
    }

    /// <summary>Merges a file's contribution into the global graph: nodes (dedup first-wins — a snaplink may already
    /// have created the same code node), structural edges (via the weight-merging <see cref="Edge"/> so cache copies
    /// stay pristine), and the unresolved bases + raw relation sites for the global resolution passes.</summary>
    private void ApplyContribution(string rel, FileContribution c)
    {
        foreach (var n in c.Nodes) Merge(n);
        foreach (var e in c.Edges) Edge(e.Source, e.Target, e.Relationship, e.Confidence, e.ProvenanceFile);
        ApplyLinks(rel, c);
    }

    /// <summary>
    /// What a file says about the rest of the code — its bases, references, signatures, attributes, calls and file
    /// mentions — handed to the passes that resolve them against every declaration.
    /// </summary>
    private void ApplyLinks(string rel, FileContribution c)
    {
        foreach (var b in c.Bases) _bases.Add((b.TypeId, b.Name, b.IsInterface, rel));
        foreach (var r in c.Refs) _rawRefs.Add((rel, r));
        foreach (var s in c.Signatures) _signatures.Add((rel, s));
        foreach (var a in c.Attributes) _attributes.Add((rel, a));
        foreach (var cc in c.Calls) _calls.Add((rel, cc));
        foreach (var fr in c.FileRefs) _fileRefs.Add((rel, fr));
    }

    /// <summary>
    /// Adds a parsed node, or folds it into the one already there.
    /// <para>
    /// The order layers run in is not the order of knowledge. A snaplink creates <c>file:Foo.cs</c> before
    /// anything has read Foo.cs, so a plain <c>TryAdd</c> here discarded the code layer's version of that
    /// node — the one that actually knows the language, the line count and the structure. The symptom was
    /// silent and selective: a file was fully parsed, its types and members were all present, and only the
    /// *file* node looked like nothing had ever read it. Whether a file happened to be a snaplink target
    /// decided whether it carried its own facts.
    /// </para>
    /// <para>Blanks are filled and unseen metadata keys added; a value already present is never overwritten,
    /// so the merge stays order-independent and the build stays deterministic.</para>
    /// </summary>
    private void Merge(GraphNode incoming)
    {
        if (!_nodes.TryGetValue(incoming.Id, out var existing)) { _nodes[incoming.Id] = incoming; return; }

        var language = string.IsNullOrEmpty(existing.Language) && !string.IsNullOrEmpty(incoming.Language);
        var file     = string.IsNullOrEmpty(existing.FilePath) && !string.IsNullOrEmpty(incoming.FilePath);
        var source   = string.IsNullOrEmpty(existing.Source) && !string.IsNullOrEmpty(incoming.Source);
        var unseen   = incoming.Metadata?.Where(kv => existing.Metadata?.ContainsKey(kv.Key) != true).ToList();
        if (!language && !file && !source && unseen is not { Count: > 0 }) return;

        existing = ForWriting(existing);
        if (language) existing.Language = incoming.Language;
        if (file) existing.FilePath = incoming.FilePath;
        if (source) existing.Source = incoming.Source;
        if (unseen is not { Count: > 0 }) return;

        existing.Metadata ??= new();
        foreach (var (key, value) in unseen) existing.Metadata[key] = value;
    }

    // ── Phase C.3 — bare nodes for every other repo file (docs / config / images / resources) ──
    // No structure to extract, but a node lets a `mentions` edge point here, and lets an agent find + locate an
    // asset it can't yet parse. Dedup first-wins keeps a richer code/structured node if one already exists.
    private void BuildAssetLayer()
    {
        if (_opts.Scope != GraphScope.WholeRepo) return;
        foreach (var full in RepoFiles.EnumerateOther(_codeRoot, _opts.MaxFiles))
        {
            var rel = Path.GetRelativePath(_codeRoot, full).Replace('\\', '/');
            Node("file:" + rel, NodeType.File, Path.GetFileName(rel), file: rel, source: rel);
        }
    }

    // ── Phase C.2 — structured project files (.xaml / .csproj / .slnx): explicit, high-certainty references ──
    // These aren't tree-sitter code, but their references are declared exactly (x:Class, ProjectReference, <Project
    // Path>), so we extract them with XDocument. Not cached (XML is cheap; there are few of these vs .cs).
    private void BuildStructuredLayer()
    {
        if (_opts.Scope != GraphScope.WholeRepo) return;

        var files = _scope is null
            ? RepoFiles.EnumerateStructured(_codeRoot, _opts.MaxFiles)
            : _scope.Where(rel => Path.GetExtension(rel).ToLowerInvariant() is ".csproj" or ".slnx" or ".sln")
                    .Select(rel => Path.Combine(_codeRoot, rel.Replace('/', Path.DirectorySeparatorChar)))
                    .Where(File.Exists);

        foreach (var full in files)
        {
            _opts.Cancellation.ThrowIfCancellationRequested();
            var rel = Path.GetRelativePath(_codeRoot, full).Replace('\\', '/');
            var ext = Path.GetExtension(rel).ToLowerInvariant();
            var fileId = "file:" + rel;
            Node(fileId, NodeType.File, Path.GetFileName(rel), file: rel, language: ext.TrimStart('.'), source: rel);

            try
            {
                switch (ext)
                {
                    case ".csproj": ExtractCsproj(rel, full, fileId, XDocument.Load(full)); break;
                    case ".slnx":   ExtractSolutionXml(rel, full, fileId, XDocument.Load(full)); break;
                    case ".sln":    ExtractSolutionLegacy(rel, full, fileId); break;
                }
            }
            catch { /* malformed file → keep just the file node */ }
        }
    }

    // ── Phase C.4 — pair each XAML view with its code-behind ─────────────────────────────────────────
    /// <summary>
    /// Joins the two halves of a XAML view — WPF's <c>.xaml</c> or Avalonia's <c>.axaml</c>, each with its <c>.cs</c>
    /// beside it (<see cref="TreeSitterLanguages.IsXamlView"/>). The two are one component to the
    /// compiler but two files to everything else, and the edges between them are exactly what a reader needs:
    /// which method handles this button, which code touches this element, which brush this control resolves.
    /// <list type="bullet">
    ///   <item><c>view_of</c> — the file → the partial class its <c>x:Class</c> names.</item>
    ///   <item><c>handles</c> — an element → the code-behind method wired to one of its events.</item>
    ///   <item><c>references</c> — a code-behind member → the named element it touches. Deliberately this
    ///   direction: the XAML compiler generates the named element's field into <c>obj/</c>, so there is no member in
    ///   the code-behind to point <em>at</em>; what exists is the code that uses it.</item>
    ///   <item><c>uses_resource</c> — an element → the <c>x:Key</c> a <c>{StaticResource}</c> resolves to.</item>
    /// </list>
    /// <para>
    /// Runs as its own pass because both halves are built by the code layer now, and nothing there orders
    /// <c>Foo.xaml</c> before <c>Foo.xaml.cs</c>.
    /// </para></summary>
    private void ResolveXamlPairing()
    {
        if (_opts.Scope != GraphScope.WholeRepo) return;

        // Every x:Key in the repo, for resolving a {StaticResource} that points at a merged dictionary.
        var keysByName = new Dictionary<string, List<GraphNode>>(StringComparer.Ordinal);
        var typesByName = new Dictionary<string, List<GraphNode>>(StringComparer.Ordinal);
        foreach (var n in _nodes.Values)
        {
            if (n.Type != NodeType.Type) continue;
            if (n.Metadata?.GetValueOrDefault("ast") is { } a && a.StartsWith("K:", StringComparison.Ordinal))
                Index(keysByName, n.Label, n);
            else if (n.FilePath is { } f && f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                Index(typesByName, n.Label, n);
        }

        foreach (var rel in _nodes.Values
                     .Where(n => n.Type == NodeType.File && n.FilePath is { } f && TreeSitterLanguages.IsXamlView(f))
                     .Select(n => n.FilePath!)
                     .Where(InScope)
                     .ToList())
        {
            var anchors = AnchorsOf(rel);
            if (anchors.Count == 0) continue;

            var codeBehind = rel + ".cs";
            var rootClass = anchors.Where(a => a.Ast.StartsWith("T:", StringComparison.Ordinal))
                                   .Select(a => a.Node.Label).FirstOrDefault();

            if (rootClass is not null && _nodes.ContainsKey("code:" + codeBehind + "#T:" + rootClass))
                Edge("file:" + rel, "code:" + codeBehind + "#T:" + rootClass, EdgeRelationship.ViewOf, provenance: rel);

            LinkXamlHandlers(rel, codeBehind);
            LinkCodeBehindUsage(rel, codeBehind, anchors);
            LinkXamlResources(rel, anchors, keysByName);
            LinkXamlTypeUses(rel, typesByName);
        }
    }

    /// <summary>An element's event handler → the code-behind method it names. The pairing is compiler-enforced,
    /// so a match is <see cref="GraphConfidence.Extracted"/>; a handler with no such method simply gets no edge,
    /// which is also what keeps the outline's deliberately permissive event heuristic from inventing one.</summary>
    private void LinkXamlHandlers(string rel, string codeBehind)
    {
        var methods = _nodes.Values
            .Where(n => n.Type == NodeType.Member && n.FilePath == codeBehind)
            .GroupBy(n => n.Label, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        if (methods.Count == 0) return;

        foreach (var m in _nodes.Values.Where(n => n.Type == NodeType.Member && n.FilePath == rel).ToList())
        {
            if (m.Metadata?.GetValueOrDefault("ast") is not { } ast) continue;
            var cut = ast.LastIndexOf("/M:", StringComparison.Ordinal);
            if (cut <= 0) continue;                       // a handler always hangs off an anchor
            var owner = "code:" + rel + "#" + ast[..cut];
            if (!_nodes.ContainsKey(owner)) continue;
            if (methods.TryGetValue(m.Label, out var target))
                Edge(owner, target.Id, EdgeRelationship.Handles, provenance: rel);
        }
    }

    /// <summary>
    /// Code-behind members that touch a named element. The <c>x:Name</c> field is compiler-generated into
    /// <c>obj/</c>, so it is never a declaration the code layer saw — the only evidence is the identifier in
    /// the code-behind, matched on a word boundary and attributed to whichever member's span contains it.
    /// Scoped to the paired file, which is also the namescope, so a name shared with another view can't cross over.
    /// </summary>
    private void LinkCodeBehindUsage(string rel, string codeBehind, List<(string Ast, GraphNode Node)> anchors)
    {
        var named = anchors.Where(a => a.Ast.StartsWith("N:", StringComparison.Ordinal)).ToList();
        if (named.Count == 0) return;

        var full = Path.Combine(_codeRoot, codeBehind.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(full) || SnaplinkTargets.ReadText(full) is not { } text) return;

        var members = _nodes.Values
            .Where(n => n.Type == NodeType.Member && n.FilePath == codeBehind
                        && n.Metadata is not null && n.Metadata.ContainsKey("line"))
            .Select(n => (Node: n,
                          Start: int.Parse(n.Metadata!["line"]),
                          End: int.TryParse(n.Metadata.GetValueOrDefault("endLine"), out var e) ? e : int.MaxValue))
            .OrderBy(x => x.End - x.Start)   // innermost span wins
            .ToList();
        if (members.Count == 0) return;

        var lines = text.Replace("\r", "").Split('\n');
        foreach (var (_, anchor) in named)
        {
            var name = anchor.Label;
            for (var i = 0; i < lines.Length; i++)
            {
                if (!ContainsWord(lines[i], name)) continue;
                var lineNo = i + 1;
                foreach (var m in members)
                    if (lineNo >= m.Start && lineNo <= m.End)
                    {
                        Edge(m.Node.Id, anchor.Id, EdgeRelationship.References, provenance: codeBehind);
                        break;
                    }
            }
        }
    }

    /// <summary>A <c>{StaticResource Key}</c> → the <c>x:Key</c> it resolves to. Resolution is genuinely
    /// ambiguous at rest (merge order decides at runtime), so it rides the confidence ladder: same file is
    /// near-certain, a single definition repo-wide is strong, and several candidates is weak rather than a guess.</summary>
    private void LinkXamlResources(string rel, List<(string Ast, GraphNode Node)> anchors,
                                   Dictionary<string, List<GraphNode>> keysByName)
    {
        var full = Path.Combine(_codeRoot, rel.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(full) || SnaplinkTargets.ReadText(full) is not { } text) return;

        // Anchors sorted innermost-first so a reference lands on the tightest element that encloses it.
        var spans = anchors
            .Select(a => (a.Node,
                          Start: int.TryParse(a.Node.Metadata?.GetValueOrDefault("line"), out var s) ? s : 0,
                          End: int.TryParse(a.Node.Metadata?.GetValueOrDefault("endLine"), out var e) ? e : int.MaxValue))
            .Where(x => x.Start > 0)
            .OrderBy(x => x.End - x.Start)
            .ToList();
        if (spans.Count == 0) return;

        var lines = text.Replace("\r", "").Split('\n');
        for (var i = 0; i < lines.Length; i++)
            foreach (Match match in ResourceRef.Matches(lines[i]))
            {
                var key = match.Groups[1].Value;
                if (!keysByName.TryGetValue(key, out var candidates)) continue;

                var lineNo = i + 1;
                var owner = spans.FirstOrDefault(x => lineNo >= x.Start && lineNo <= x.End).Node;
                if (owner is null) continue;

                var sameFile = candidates.Where(c => c.FilePath == rel).ToList();
                var (target, confidence) = sameFile.Count == 1 ? (sameFile[0], GraphConfidence.NearCertain)
                    : candidates.Count == 1 ? (candidates[0], GraphConfidence.Strong)
                    : (candidates[0], GraphConfidence.Weak);
                Edge(owner.Id, target.Id, EdgeRelationship.UsesResource, confidence, provenance: rel);
            }
    }

    private static readonly Regex ResourceRef =
        new(@"\{\s*(?:Static|Dynamic)Resource\s+([A-Za-z_][\w.]*)\s*\}", RegexOptions.Compiled);

    /// <summary>A namespace-prefixed name: an element <c>&lt;ctrl:ActivityTicker&gt;</c>, or a type argument
    /// <c>{x:Type vmo:PromptOverlay}</c>. The prefix is what marks it as one of ours rather than a framework tag.</summary>
    private static readonly Regex PrefixedTypeUse =
        new(@"[<{]\s*(?:x:Type\s+)?(?<prefix>[A-Za-z_]\w*):(?<name>[A-Za-z_]\w*)", RegexOptions.Compiled);

    /// <summary>An attached property — <c>ctrl:FocusOnLoad.Enabled="True"</c>. The type is named by an
    /// attribute rather than a tag, which is the other half of how a view uses one of our classes.</summary>
    private static readonly Regex PrefixedAttachedUse =
        new(@"[\s{](?<prefix>[A-Za-z_]\w*):(?<name>[A-Za-z_]\w*)\.[A-Za-z_]", RegexOptions.Compiled);

    /// <summary>The type a view states its bindings are against — <c>x:DataType="vm:EditorViewModel"</c>, Avalonia's
    /// compiled-binding declaration. Constructed by nothing in the view, it is still a use: the compiler checks every
    /// binding beneath it against that type.</summary>
    private static readonly Regex PrefixedDataTypeUse =
        new(@"\bx:DataType\s*=\s*""\s*(?<prefix>[A-Za-z_]\w*):(?<name>[A-Za-z_]\w*)", RegexOptions.Compiled);

    /// <summary>An xmlns a view declares: the prefix, and the URI — a CLR namespace, or a framework's own.</summary>
    private static readonly Regex XmlnsDeclaration =
        new(@"\bxmlns:(?<prefix>[A-Za-z_][\w.-]*)\s*=\s*""(?<uri>[^""]*)""", RegexOptions.Compiled);

    /// <summary>
    /// A view's use of a CLR type — <c>&lt;ctrl:ActivityTicker/&gt;</c>, <c>&lt;conv:BoolToVis/&gt;</c>,
    /// <c>{x:Type vmo:PromptOverlay}</c>.
    /// <para>
    /// Without this a control or converter written for XAML has no incoming edge at all: it is constructed by
    /// the XAML loader, so no C# ever names it. That reads as dead code, and the whole class of "used only
    /// from a view" was the bulk of what an orphan search first turned up.
    /// </para>
    /// Only prefixed names are considered — an unprefixed tag is a framework type (<c>Grid</c>, <c>Border</c>)
    /// and matching those against our type index would invent edges from a coincidence of naming.
    /// </summary>
    private void LinkXamlTypeUses(string rel, Dictionary<string, List<GraphNode>> typesByName)
    {
        var full = Path.Combine(_codeRoot, rel.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(full) || SnaplinkTargets.ReadText(full) is not { } text) return;

        // A prefix that names a CLR namespace says which of several same-named types it means; one bound to a framework
        // URI says nothing, and only a name that is one type of ours resolves.
        var clrByPrefix = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match x in XmlnsDeclaration.Matches(text))
            if (ClrNamespaceOf(x.Groups["uri"].Value) is { } clr) clrByPrefix[x.Groups["prefix"].Value] = clr;

        foreach (var pattern in new[] { PrefixedTypeUse, PrefixedAttachedUse, PrefixedDataTypeUse })
            foreach (Match m in pattern.Matches(text))
            {
                var types = TypesCalled(m.Groups["name"].Value, typesByName);
                if (clrByPrefix.TryGetValue(m.Groups["prefix"].Value, out var stated))
                    types = [.. types.Where(t => DeclaredNamespace(t[0].FilePath!) == stated)];
                if (types is not [var parts]) continue;
                foreach (var part in parts)
                    Edge("file:" + rel, part.Id, EdgeRelationship.References, GraphConfidence.Strong, provenance: rel);
            }
    }

    /// <summary>A binding's markup: <c>{Binding …}</c>, and Avalonia's explicit <c>{CompiledBinding …}</c> and
    /// <c>{ReflectionBinding …}</c>, which name their path the same way.</summary>
    private static readonly Regex BindingRef = new(@"\{\s*(?:Compiled|Reflection)?Binding\s+([^}]+)\}", RegexOptions.Compiled);

    private static readonly Regex DesignInstance =
        new(@"d:DataContext\s*=\s*""\{\s*d:DesignInstance[^}]*?Type\s*=\s*(?:\{\s*x:Type\s+)?(?:\w+:)?(\w+)", RegexOptions.Compiled);

    // ── Phase D.2 — bindings → the ViewModel member they name ────────────────────────────────────────
    /// <summary>
    /// Resolves <c>{Binding Foo}</c> to the ViewModel property it names — the edge that answers "what drives
    /// this control", which is otherwise a guess from the outside.
    /// <para>
    /// The DataContext is a runtime value, so this resolves it only where the view states it. An element's
    /// <c>x:DataType</c> — Avalonia's compiled-binding type, checked by its compiler — is the type of every binding on
    /// and below it, and is <see cref="GraphConfidence.Extracted"/>. Where no element states one, the view's own type
    /// stands for its root (<see cref="ViewModelFor"/>). A template, a keyed resource and an element handed a
    /// <c>DataContext</c> each start a scope of their own: their bindings are read against something else at runtime,
    /// so without a type of their own — an <c>x:DataType</c>, or a template's <c>DataType</c>, stated but not compiler-checked
    /// and so <see cref="GraphConfidence.Strong"/> — they resolve against nothing rather than against the view's: a wrong
    /// binding edge is what would make the whole layer untrustworthy. A stated type is found through the view's xmlns and
    /// is every part of a partial class (<see cref="DataTypeNamed"/>).
    /// </para>
    /// It runs after <see cref="ResolveReferences"/> because that is what produces the code-behind's instantiation
    /// edges the root's fallback reads.
    /// </summary>
    private void ResolveXamlBindings()
    {
        if (_opts.Scope != GraphScope.WholeRepo) return;

        var typesByName = new Dictionary<string, List<GraphNode>>(StringComparer.Ordinal);
        foreach (var n in _nodes.Values)
            if (n.Type == NodeType.Type && n.FilePath is { } f && f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                Index(typesByName, n.Label, n);
        var surfaces = new Dictionary<string, Dictionary<string, GraphNode>>(StringComparer.Ordinal);

        foreach (var rel in _nodes.Values
                     .Where(n => n.Type == NodeType.File && n.FilePath is { } f && TreeSitterLanguages.IsXamlView(f))
                     .Select(n => n.FilePath!)
                     .Where(InScope)
                     .ToList())
        {
            var full = Path.Combine(_codeRoot, rel.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(full) || SnaplinkTargets.ReadText(full) is not { } text) continue;
            if (!BindingRef.IsMatch(text)) continue;

            // The element tree is what a data context is scoped by. A view that does not load as XML is mid-edit, and its
            // bindings wait until it does.
            XDocument document;
            try { document = XDocument.Parse(text, LoadOptions.SetLineInfo); }
            catch (XmlException) { continue; }
            if (document.Root is not { } root) continue;

            var anchors = AnchorsOf(rel)
                .Select(a => (a.Node,
                              Start: int.TryParse(a.Node.Metadata?.GetValueOrDefault("line"), out var s) ? s : 0,
                              End: int.TryParse(a.Node.Metadata?.GetValueOrDefault("endLine"), out var e) ? e : int.MaxValue))
                .Where(a => a.Start > 0)
                .OrderBy(a => a.End - a.Start)   // innermost first, so a binding lands on the tightest anchor around it
                .ToList();
            if (anchors.Count == 0) continue;

            Bind(root, ViewModelFor(rel, text, typesByName));

            void Bind(XElement element, (GraphNode? Vm, double Confidence) around)
            {
                // x:DataType is the compiler's; a template's own DataType names the item it is chosen for, which is stated but
                // not checked against its bindings.
                var stated    = element.Attribute(XamlLanguageNamespace + "DataType");
                var templated = stated is null && StartsDataScope(element) ? element.Attribute("DataType") : null;
                (GraphNode? Vm, double Confidence) own =
                      stated is not null    ? (DataTypeNamed(element, stated.Value, typesByName), GraphConfidence.Extracted)
                    : templated is not null ? (DataTypeNamed(element, templated.Value, typesByName), GraphConfidence.Strong)
                    : element.Attribute(XamlLanguageNamespace + "Key") is not null || StartsDataScope(element) ? (null, 0)
                    : around;
                (GraphNode? Vm, double Confidence) below = stated is null && templated is null && SetsDataContext(element) ? (null, 0) : own;

                foreach (var attribute in element.Attributes())
                {
                    // The DataContext an element is handed is read in the scope it sits in; the rest of it reads what it was handed.
                    var scope = attribute.Name == "DataContext" ? own : below;
                    if (scope.Vm is not { } vm || BindingSurface(vm, typesByName, surfaces) is not { Count: > 0 } surface) continue;

                    var line = ((IXmlLineInfo)attribute).LineNumber;
                    foreach (Match m in BindingRef.Matches(attribute.Value))
                    {
                        if (BindingPath(m.Groups[1].Value) is not { } path || !surface.TryGetValue(path, out var property)) continue;
                        if (anchors.FirstOrDefault(a => line >= a.Start && line <= a.End).Node is not { } owner) continue;
                        Edge(owner.Id, property.Id, EdgeRelationship.BindsTo, scope.Confidence, provenance: rel);
                    }
                }

                foreach (var child in element.Elements()) Bind(child, below);
            }
        }
    }

    /// <summary>The XAML language namespace — <c>x:</c> by convention, the same URI in WPF and Avalonia.</summary>
    private static readonly XNamespace XamlLanguageNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";

    /// <summary>A type a view names — <c>vm:EditorViewModel</c>, or <c>{x:Type vm:EditorViewModel}</c> — as its xmlns prefix
    /// and its own name.</summary>
    private static readonly Regex DataTypeName =
        new(@"^\s*(?:\{\s*x:Type\s+)?(?:(?<prefix>[A-Za-z_]\w*):)?(?:\w+[.+])*(?<name>[A-Za-z_]\w*)\s*\}?\s*$", RegexOptions.Compiled);

    /// <summary>
    /// The one type of ours a view names, read where the view puts it: its xmlns prefix is a CLR namespace
    /// (<c>using:</c> in Avalonia, <c>clr-namespace:</c> in WPF), and the type is the one of that name declared in that
    /// namespace — every part of it, if it is partial. Null when the prefix is the framework's, or nothing or several of
    /// ours answer: a stated type that cannot be pinned leaves its scope unresolved rather than falling back to the one
    /// around it.
    /// </summary>
    private GraphNode? DataTypeNamed(XElement element, string value, Dictionary<string, List<GraphNode>> typesByName)
    {
        if (DataTypeName.Match(value) is not { Success: true } m) return null;
        var prefix = m.Groups["prefix"].Value;
        var xmlns  = prefix.Length > 0 ? element.GetNamespaceOfPrefix(prefix) : element.GetDefaultNamespace();
        if (xmlns is null || ClrNamespaceOf(xmlns) is not { } clr) return null;

        return TypesCalled(m.Groups["name"].Value, typesByName)
                   .Where(parts => DeclaredNamespace(parts[0].FilePath!) == clr).ToList() is [var only]
            ? only[0]
            : null;
    }

    /// <summary>The CLR namespace an xmlns maps to, or null when it is a framework's own URI.</summary>
    private static string? ClrNamespaceOf(XNamespace xmlns)
    {
        var uri = xmlns.NamespaceName;
        if (uri.StartsWith("using:", StringComparison.Ordinal)) return uri["using:".Length..];
        if (!uri.StartsWith("clr-namespace:", StringComparison.Ordinal)) return null;
        var rest = uri["clr-namespace:".Length..];
        return rest.IndexOf(';') is var semi and >= 0 ? rest[..semi] : rest;
    }

    /// <summary>
    /// Every type of ours with this name, each as its parts. A partial class is one type to the compiler and one node per
    /// file to the graph — a view-model the MVVM Toolkit generates into is always partial — so the parts are the nodes
    /// that share a name, a path inside their file and the namespace their file declares. Two types of one name in
    /// different namespaces (a view-model each app keeps) stay two.
    /// </summary>
    private List<List<GraphNode>> TypesCalled(string name, Dictionary<string, List<GraphNode>> typesByName)
    {
        if (!typesByName.TryGetValue(name, out var candidates)) return [];
        if (candidates.Count == 1) return [[candidates[0]]];
        return [.. candidates.GroupBy(n => (DeclaredNamespace(n.FilePath!), n.Metadata?.GetValueOrDefault("ast")))
                             .Select(g => g.ToList())];
    }

    /// <summary>The parts of the type <paramref name="part"/> is one of — itself alone when it is not partial.</summary>
    private List<GraphNode> PartsOfType(GraphNode part, Dictionary<string, List<GraphNode>> typesByName) =>
        TypesCalled(part.Label, typesByName).FirstOrDefault(parts => parts.Contains(part)) ?? [part];

    /// <summary>The namespace a C# file declares, read once per file.</summary>
    private string? DeclaredNamespace(string relPath)
    {
        if (_declaredNamespaces.TryGetValue(relPath, out var known)) return known;
        var full = Path.Combine(_codeRoot, relPath.Replace('/', Path.DirectorySeparatorChar));
        var text = File.Exists(full) ? SnaplinkTargets.ReadText(full) : null;
        return _declaredNamespaces[relPath] = text is null ? null : StructuralEdit.NamespaceOf("c-sharp", text);
    }

    private readonly Dictionary<string, string?> _declaredNamespaces = new(StringComparer.Ordinal);

    /// <summary>A template's content is bound to whatever it is applied to — an item, a templated control — never to the
    /// view around it. A property element (<c>ListBox.ItemTemplate</c>) is not one; the template it holds is.</summary>
    private static bool StartsDataScope(XElement element) =>
        element.Name.LocalName is var local && !local.Contains('.') && local.EndsWith("Template", StringComparison.Ordinal);

    /// <summary>Whether an element is handed a DataContext of its own — as an attribute, or as a property element.</summary>
    private static bool SetsDataContext(XElement element) =>
        element.Attribute("DataContext") is not null
        || element.Elements().Any(c => c.Name.LocalName == element.Name.LocalName + ".DataContext");

    /// <summary>The names a view can bind to on a view-model: the members of every part of it, and the ones the MVVM
    /// Toolkit generates from them. Worked out once per view-model, since several views share one.</summary>
    private Dictionary<string, GraphNode> BindingSurface(GraphNode vm, Dictionary<string, List<GraphNode>> typesByName,
                                                         Dictionary<string, Dictionary<string, GraphNode>> surfaces)
    {
        if (surfaces.TryGetValue(vm.Id, out var known)) return known;

        var properties = new Dictionary<string, GraphNode>(StringComparer.Ordinal);
        foreach (var part in PartsOfType(vm, typesByName))
        {
            var prefix = part.Metadata?.GetValueOrDefault("ast") + "/";
            foreach (var member in _nodes.Values.Where(n => n.Type == NodeType.Member && n.FilePath == part.FilePath
                                                            && n.Metadata?.GetValueOrDefault("ast") is { } a
                                                            && a.StartsWith(prefix, StringComparison.Ordinal)))
                properties.TryAdd(member.Label, member);
            AddGeneratedMvvmNames(part, prefix, properties);
        }
        return surfaces[vm.Id] = properties;
    }

    /// <summary>
    /// Adds the names the MVVM Toolkit generates, pointing at the declaration that produces them:
    /// <c>[ObservableProperty] private bool _wordWrap</c> → <c>WordWrap</c>, and
    /// <c>[RelayCommand] private void Save()</c> → <c>SaveCommand</c>.
    /// <para>
    /// Without this almost nothing resolves, because those are the names a view actually binds to and they
    /// exist only in generated source no parser here ever sees — the same shape as the <c>x:Name</c> field.
    /// The attribute is the evidence, so this is a mapping rather than a naming guess.
    /// </para></summary>
    private void AddGeneratedMvvmNames(GraphNode vm, string prefix, Dictionary<string, GraphNode> into)
    {
        foreach (var (relPath, attr) in _attributes)
        {
            if (relPath != vm.FilePath || !attr.TargetAst.StartsWith(prefix, StringComparison.Ordinal)) continue;
            if (!_nodes.TryGetValue("code:" + relPath + "#" + attr.TargetAst, out var member)) continue;

            string? generated = attr.AttrName switch
            {
                "ObservableProperty" => PascalCase(member.Label.TrimStart('_')),
                "RelayCommand" => TrimSuffix(member.Label, "Async") + "Command",
                _ => null,
            };
            if (generated is { Length: > 0 }) into[generated] = member;
        }

        static string PascalCase(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
        static string TrimSuffix(string s, string suffix) =>
            s.EndsWith(suffix, StringComparison.Ordinal) && s.Length > suffix.Length ? s[..^suffix.Length] : s;
    }

    /// <summary>The view's own DataContext type where no element states one with <c>x:DataType</c>: an explicit
    /// <c>d:DesignInstance</c>, else the single view-model the code-behind uses, else a unique name match — each
    /// weaker than the last, and marked so; null when none answers.</summary>
    private (GraphNode? Vm, double Confidence) ViewModelFor(
        string rel, string text, Dictionary<string, List<GraphNode>> typesByName)
    {
        if (DesignInstance.Match(text) is { Success: true } d
            && TypesCalled(d.Groups[1].Value, typesByName) is [var declared])
            return (declared[0], GraphConfidence.Extracted);

        // Else: the single *ViewModel the code-behind is seen to use. Not just `new FooViewModel(...)` — the
        // usual shape here is `DataContext = _vm;` over an injected field, so any reference the code layer
        // already resolved out of that file counts. Exactly one type, or nothing: two candidates is not an answer,
        // but the parts of one partial view-model are one.
        var codeBehind = rel + ".cs";
        var used = _edges.Values
            .Where(e => e.ProvenanceFile == codeBehind)
            .Select(e => _nodes.GetValueOrDefault(e.Target))
            .Where(n => n is { Type: NodeType.Type }
                        && n.Label.EndsWith("ViewModel", StringComparison.Ordinal)
                        && n.FilePath != codeBehind)
            .GroupBy(n => (DeclaredNamespace(n!.FilePath!), n.Label, n.Metadata?.GetValueOrDefault("ast")))
            .ToList();
        if (used is [var one]) return (one.First(), GraphConfidence.Strong);

        // Last: the naming convention. Weaker evidence than the file stating its type, and marked as such —
        // but name resolution is how every other cross-file edge in this graph is worked out, and a DataContext
        // assigned from an injected field leaves nothing stronger to go on. A unique type only.
        var stem = Path.GetFileNameWithoutExtension(rel);
        foreach (var candidate in new[] { stem + "Model", stem + "ViewModel" })
            if (candidate.EndsWith("ViewModel", StringComparison.Ordinal)
                && TypesCalled(candidate, typesByName) is [var byName])
                return (byName[0], GraphConfidence.Reasonable);

        return (null, 0);
    }

    /// <summary>The first segment of a binding's property path, or null when the binding names something other
    /// than a plain path on the current DataContext (another element, an ancestor, its own source).</summary>
    private static string? BindingPath(string inner)
    {
        if (inner.Contains("RelativeSource", StringComparison.Ordinal)
            || inner.Contains("ElementName", StringComparison.Ordinal)
            || inner.Contains("Source=", StringComparison.Ordinal)) return null;

        var first = inner.Split(',')[0].Trim();
        if (first.StartsWith("Path=", StringComparison.Ordinal)) first = first[5..].Trim();
        else if (first.Contains('=', StringComparison.Ordinal)) return null;   // a named option, not a path

        var cut = first.IndexOfAny(['.', '[', '(', '/', ' ']);
        if (cut >= 0) first = first[..cut];
        return first.Length > 0 && (char.IsLetter(first[0]) || first[0] == '_') ? first : null;
    }

    /// <summary>The XAML anchors declared by one file, each with its structure path.</summary>
    private List<(string Ast, GraphNode Node)> AnchorsOf(string rel) =>
        [.. _nodes.Values
            .Where(n => n.Type == NodeType.Type && n.FilePath == rel
                        && n.Metadata?.GetValueOrDefault("ast") is { Length: > 0 })
            .Select(n => (Ast: n.Metadata!["ast"], Node: n))];

    /// <summary>Whole-word containment — <c>Root</c> must not match <c>RootGrid</c>.</summary>
    private static bool ContainsWord(string line, string word)
    {
        var i = 0;
        while ((i = line.IndexOf(word, i, StringComparison.Ordinal)) >= 0)
        {
            var before = i == 0 || (!char.IsLetterOrDigit(line[i - 1]) && line[i - 1] != '_');
            var afterAt = i + word.Length;
            var after = afterAt >= line.Length || (!char.IsLetterOrDigit(line[afterAt]) && line[afterAt] != '_');
            if (before && after) return true;
            i += word.Length;
        }
        return false;
    }

    /// <summary>A project's <c>ProjectReference</c>/<c>PackageReference</c> — the build dependency graph.</summary>
    private void ExtractCsproj(string rel, string full, string fileId, XDocument doc)
    {
        var dir = Path.GetDirectoryName(full)!;

        // The properties that say what a project *is*. They were already in the XML this pass has open, and
        // dropping them left the graph unable to answer "which of these are executables" — the one question
        // a solution's project list most obviously invites. `OutputType` absent means a library, which is the
        // SDK's own default, so record that rather than leaving the fact missing.
        string? Property(string name) => doc.Descendants()
            .FirstOrDefault(e => e.Name.LocalName == name && !string.IsNullOrWhiteSpace(e.Value))?.Value.Trim();

        // Carry the language even though the structured layer usually created this node already: node creation
        // is first-wins, so whichever call arrives first decides, and a language-less winner makes a parsed
        // project look unparsed (which is exactly what `graph list --unparsed` keys off).
        var project = Node(fileId, NodeType.File, Path.GetFileName(rel), file: rel,
                           language: Path.GetExtension(rel).TrimStart('.').ToLowerInvariant(), source: rel);
        Meta(project, "output_type", (Property("OutputType") ?? "Library").ToLowerInvariant());
        if ((Property("TargetFramework") ?? Property("TargetFrameworks")) is { Length: > 0 } tfm)
            Meta(project, "target_framework", tfm);

        // The SDK is what a project says it *is*, and it is the only such statement some projects make.
        // A test project may declare nothing but Sdk="MSTest.Sdk/3.6.4" — no package reference, no naming
        // convention — so inferring "this is a test project" from a dependency works in one repository and
        // silently fails in the next. Sdk="Microsoft.NET.Sdk.Web", "WixToolset.Sdk" and friends are the same
        // fact for other project kinds.
        if (doc.Root?.Attribute("Sdk")?.Value is { Length: > 0 } sdk) Meta(project, "sdk", sdk);
        foreach (var pr in doc.Descendants().Where(e => e.Name.LocalName == "ProjectReference"))
            if (pr.Attribute("Include")?.Value is { Length: > 0 } inc
                && ToRel(Path.GetFullPath(Path.Combine(dir, inc.Replace('\\', Path.DirectorySeparatorChar)))) is { } target)
            {
                var tid = "file:" + target;
                Node(tid, NodeType.File, Path.GetFileName(target), file: target, language: "csproj", source: target);
                Edge(fileId, tid, EdgeRelationship.DependsOn, provenance: rel);
            }

        foreach (var pk in doc.Descendants().Where(e => e.Name.LocalName == "PackageReference"))
            if (pk.Attribute("Include")?.Value is { Length: > 0 } name)
            {
                var ext = "external:" + name;
                Node(ext, NodeType.External, name, confidence: GraphConfidence.Speculative);
                Edge(fileId, ext, EdgeRelationship.DependsOn, provenance: rel);
            }
    }

    /// <summary>A modern <c>.slnx</c> lists its member projects as <c>&lt;Project Path="..."/&gt;</c>.</summary>
    private void ExtractSolutionXml(string rel, string full, string fileId, XDocument doc)
    {
        var dir = Path.GetDirectoryName(full)!;
        foreach (var p in doc.Descendants().Where(e => e.Name.LocalName == "Project"))
            if (p.Attribute("Path")?.Value is { Length: > 0 } path)
                LinkSolutionProject(rel, dir, fileId, path);
    }

    /// <summary>The legacy <c>.sln</c> format isn't XML — pull member project paths from its <c>Project(...) =</c> lines.</summary>
    private void ExtractSolutionLegacy(string rel, string full, string fileId)
    {
        var dir = Path.GetDirectoryName(full)!;
        foreach (var line in File.ReadLines(full))
        {
            if (!line.StartsWith("Project(", StringComparison.Ordinal)) continue;
            var parts = line.Split(',');
            if (parts.Length >= 2 && parts[1].Trim().Trim('"') is { Length: > 0 } path
                && path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                LinkSolutionProject(rel, dir, fileId, path);
        }
    }

    private void LinkSolutionProject(string rel, string solutionDir, string fileId, string projectPath)
    {
        if (ToRel(Path.GetFullPath(Path.Combine(solutionDir, projectPath.Replace('\\', Path.DirectorySeparatorChar)))) is not { } target) return;
        var tid = "file:" + target;
        Node(tid, NodeType.File, Path.GetFileName(target), file: target, language: "csproj", source: target);
        Edge(fileId, tid, EdgeRelationship.Contains, provenance: rel);
    }

    // ── Phase D — inferred edges: resolve call / instantiation / signature / attribute sites against the symbol set ──
    private void ResolveReferences()
    {
        if (_rawRefs.Count == 0 && _signatures.Count == 0 && _attributes.Count == 0 && _calls.Count == 0) return;

        var membersByName = new Dictionary<string, List<GraphNode>>(StringComparer.Ordinal);
        var typesByName = new Dictionary<string, List<GraphNode>>(StringComparer.Ordinal);
        foreach (var n in _nodes.Values)
        {
            if (n.Type == NodeType.Member) Index(membersByName, n.Label, n);
            else if (n.Type == NodeType.Type) Index(typesByName, n.Label, n);
        }

        // Two passes, because a mention must never restate something already said more precisely: a member that
        // constructs Foo also mentions Foo in the `new` itself, and `instantiates` is the truer edge.
        var linked = new HashSet<(string Source, string Target)>();
        foreach (var (relPath, r) in _rawRefs)
        {
            if (r.Kind == RawRefKind.Mention) continue;
            var sourceId = "code:" + relPath + "#" + r.FromAst;
            if (!_nodes.ContainsKey(sourceId)) continue;   // enclosing member isn't in the graph

            if (r.Kind == RawRefKind.Call)
            {
                // An unresolved call is a built-in / library method — skip it rather than guess or explode the graph.
                if (ResolveCall(membersByName, r.Name, relPath) is { } hit)
                {
                    Edge(sourceId, hit.Node.Id, EdgeRelationship.Calls, hit.Confidence, provenance: relPath);
                    linked.Add((sourceId, hit.Node.Id));
                }
            }
            else if (ResolveMention(typesByName, r.Name, relPath) is { } hit)   // New → instantiates
            {
                Edge(sourceId, hit.Node.Id, EdgeRelationship.Instantiates, hit.Confidence, provenance: relPath);
                linked.Add((sourceId, hit.Node.Id));
            }
            else
            {
                var ext = "external:" + r.Name;
                Node(ext, NodeType.External, r.Name, confidence: GraphConfidence.Speculative);
                Edge(sourceId, ext, EdgeRelationship.Instantiates, GraphConfidence.Speculative, provenance: relPath);
            }
        }

        ResolveMentions(typesByName, linked);
        ResolveHyperEdges(membersByName, typesByName);
    }

    /// <summary>
    /// A named-but-not-invoked type becomes a <c>references</c> edge. Unlike <c>new X</c>, an unresolved mention
    /// is <b>dropped rather than made external</b>: nearly every type a member names is a framework one, so
    /// stubbing them would bury the repo's own graph under <c>external:Task</c> and friends without answering
    /// anything. A mention is therefore only ever evidence about a type this repo actually declares.
    /// </summary>
    private void ResolveMentions(Dictionary<string, List<GraphNode>> typesByName, HashSet<(string, string)> linked)
    {
        foreach (var (relPath, r) in _rawRefs)
        {
            if (r.Kind != RawRefKind.Mention) continue;
            var sourceId = "code:" + relPath + "#" + r.FromAst;
            if (!_nodes.ContainsKey(sourceId)) continue;
            if (ResolveMention(typesByName, r.Name, relPath) is not { } hit) continue;
            if (OwningTypeId(sourceId) == hit.Node.Id) continue;   // a member naming its own type says nothing
            if (!linked.Add((sourceId, hit.Node.Id))) continue;
            Edge(sourceId, hit.Node.Id, EdgeRelationship.References, hit.Confidence, provenance: relPath);
        }
    }

    /// <summary>
    /// Resolves a called name, refusing the matches the language itself would refuse. A bare method name is
    /// the most collision-prone thing in the graph — every <c>.Where(…)</c>, <c>.Trim()</c> and
    /// <c>.StartsWith(…)</c> in the repository is a call to the BCL, and name-only matching happily bound all
    /// of them to whatever local declaration shared the name: one private helper called <c>Where</c> was
    /// collecting 488 callers, and <c>EndpointRole.Return</c> — a const string — was collecting 128.
    ///
    /// <list type="number">
    /// <item><b>Only a method can be called.</b> A field, a property or an enum member sharing the name is
    /// not a call target, whatever the text says.</item>
    /// <item><b>A private member is invisible from another file.</b> Now checkable, because visibility is
    /// recorded on the node.</item>
    /// <item><b>A call does not cross languages</b>, for the same reason a mention does not.</item>
    /// </list>
    /// Nothing here invents an edge; each rule only declines one the compiler would have declined.
    /// </summary>
    private (GraphNode Node, double Confidence)? ResolveCall(
        Dictionary<string, List<GraphNode>> index, string name, string relPath)
    {
        // Rejecting AFTER the normal resolve, never narrowing before it. Narrowing first looks tidier and is
        // a trap: dropping a candidate can leave one survivor where there were two, turning a name the
        // resolver used to abandon as ambiguous into a confident wrong edge. Filtering first made a LINQ
        // `Select` bind to one ViewModel's method 909 times. This shape can only ever remove an edge.
        if (ResolveOne(index, name, relPath) is not { } hit) return null;

        var node = hit.Node;
        if (node.FilePath == relPath) return hit;   // same file: the compiler's scope, and ours

        if (node.Language is not null && node.Language != TreeSitterLanguages.ForFile(relPath)) return null;
        if (node.Metadata?.GetValueOrDefault("kind") is { } kind and not ("method" or "constructor")) return null;
        if (node.Metadata?.GetValueOrDefault("visibility") == "private") return null;
        return hit;
    }

    /// <summary>
    /// Resolves a bare type name (a mention, or the type in a `new`) written in <paramref name="relPath"/>,
    /// applying two rules the general
    /// resolver cannot. Both exist because a bare type identifier has nothing to
    /// anchor it, so a common name will otherwise land on whatever single declaration happens to share it.
    ///
    /// <list type="number">
    /// <item><b>A nested type is not addressable by its simple name from another file.</b> C# requires
    /// <c>Outer.Inner</c>. Without this, one <c>ProtoValue.List</c> record swallowed every <c>List&lt;T&gt;</c>
    /// in the repository — 1,422 edges to a type none of them had ever heard of.</item>
    /// <item><b>A mention does not cross languages.</b> A C# file naming <c>Color</c> cannot mean a type
    /// declared in a TypeScript fixture, however unique that name happens to be in the graph.</item>
    /// </list>
    /// </summary>
    private (GraphNode Node, double Confidence)? ResolveMention(
        Dictionary<string, List<GraphNode>> index, string name, string relPath)
    {
        // Reject after resolving, never narrow before it — see ResolveCall for why that distinction matters.
        if (ResolveOne(index, name, relPath) is not { } hit) return null;

        var node = hit.Node;
        if (node.FilePath == relPath) return hit;

        if (node.Language is not null && node.Language != TreeSitterLanguages.ForFile(relPath)) return null;
        if (node.Metadata?.GetValueOrDefault("ast") is { } ast && ast.Contains('/')) return null;
        return hit;
    }

    /// <summary>The type a code node belongs to — <c>code:F.cs#T:A/M:B</c> → <c>code:F.cs#T:A</c>, or null when
    /// the node is already a type.</summary>
    private static string? OwningTypeId(string id)
    {
        var cut = id.LastIndexOf('/');
        return cut > 0 && id.IndexOf('#') is var hash && hash > 0 && cut > hash ? id[..cut] : null;
    }

    // ── Phase D.2 — n-ary hyperedges: signature (member→return,params), annotated (target→attr), calls (caller→callee,args) ──
    private void ResolveHyperEdges(
        Dictionary<string, List<GraphNode>> membersByName,
        Dictionary<string, List<GraphNode>> typesByName)
    {
        // signature: a member linked to the repo types in its return + parameters (external/primitive types skipped,
        // so the hyperedge only ever relates intra-repo dependencies, not `string`/`int`/`Task`).
        foreach (var (relPath, s) in _signatures)
        {
            var memberId = "code:" + relPath + "#" + s.MemberAst;
            if (!_nodes.ContainsKey(memberId)) continue;

            var eps = new List<HyperEndpoint> { new() { Node = memberId, Role = EndpointRole.Member } };
            var confidence = GraphConfidence.Extracted;

            if (s.ReturnType is { } rt && ResolveOne(typesByName, rt, relPath) is { } rh)
            {
                eps.Add(new HyperEndpoint { Node = rh.Node.Id, Role = EndpointRole.Return, Confidence = rh.Confidence });
                confidence = Math.Min(confidence, rh.Confidence);
            }
            for (var i = 0; i < s.ParamTypes.Count; i++)
                if (ResolveOne(typesByName, s.ParamTypes[i], relPath) is { } ph)
                {
                    eps.Add(new HyperEndpoint { Node = ph.Node.Id, Role = EndpointRole.Param, Ordinal = i, Confidence = ph.Confidence });
                    confidence = Math.Min(confidence, ph.Confidence);
                }

            if (eps.Count >= 2) HyperEdge(HyperRelationship.Signature, eps, confidence, relPath);
        }

        // annotated: a type/member linked to the attribute applied to it (C# drops the `Attribute` suffix, so try
        // both `Foo` and `FooAttribute`; an unresolved attribute is a library one → an external node).
        foreach (var (relPath, a) in _attributes)
        {
            var targetId = "code:" + relPath + "#" + a.TargetAst;
            if (!_nodes.ContainsKey(targetId)) continue;

            var hit = ResolveOne(typesByName, a.AttrName, relPath)
                      ?? ResolveOne(typesByName, a.AttrName + "Attribute", relPath);
            string attrId;
            double confidence;
            if (hit is { } h)
            {
                attrId = h.Node.Id;
                confidence = h.Confidence;
            }
            else
            {
                attrId = "external:" + a.AttrName;
                Node(attrId, NodeType.External, a.AttrName, confidence: GraphConfidence.Speculative);
                confidence = GraphConfidence.Speculative;
            }

            var eps = new List<HyperEndpoint>
            {
                new() { Node = targetId, Role = EndpointRole.Target },
                new() { Node = attrId, Role = EndpointRole.Attr },
            };
            var edge = HyperEdge(HyperRelationship.Annotated, eps, confidence, relPath);
            if (edge is not null && a.ArgCount > 0) (edge.Metadata ??= new())["arg_count"] = a.ArgCount.ToString();
        }

        // calls (enriched): a resolved call whose arguments create objects → caller, callee, and the arg types.
        foreach (var (relPath, c) in _calls)
        {
            var callerId = "code:" + relPath + "#" + c.FromAst;
            if (!_nodes.ContainsKey(callerId)) continue;
            if (ResolveOne(membersByName, c.Callee, relPath) is not { } callee) continue;

            var eps = new List<HyperEndpoint>
            {
                new() { Node = callerId, Role = EndpointRole.Caller },
                new() { Node = callee.Node.Id, Role = EndpointRole.Callee, Confidence = callee.Confidence },
            };
            for (var i = 0; i < c.NewArgTypes.Count; i++)
                if (ResolveOne(typesByName, c.NewArgTypes[i], relPath) is { } ah)
                    eps.Add(new HyperEndpoint { Node = ah.Node.Id, Role = EndpointRole.Arg, Ordinal = i, Confidence = ah.Confidence });

            if (eps.Count >= 3) HyperEdge(HyperRelationship.Calls, eps, callee.Confidence, relPath);   // ≥1 resolved arg
        }
    }

    // ── Phase D.3 — file mentions: resolve file-like string literals to the repo file they name (a low-confidence hint) ──
    // Uses the same "unique match or skip" discipline as the symbol resolver, so an ambiguous name (README.md, many)
    // is dropped, a distinctive one (default-filemap.json, one) links. Gives an otherwise-parseless asset a starting place.
    private void ResolveFileMentions()
    {
        if (_fileRefs.Count == 0) return;

        var byRel = new Dictionary<string, GraphNode>(StringComparer.OrdinalIgnoreCase);
        var byName = new Dictionary<string, List<GraphNode>>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in _nodes.Values)
            if (n.Type == NodeType.File && n.FilePath is { Length: > 0 } fp)
            {
                byRel[fp] = n;
                Index(byName, Path.GetFileName(fp), n);
            }

        foreach (var (relPath, r) in _fileRefs)
        {
            var sourceId = "code:" + relPath + "#" + r.FromAst;
            if (!_nodes.ContainsKey(sourceId)) continue;

            var hit = ResolveFile(r.Token, byRel, byName);
            if (hit is null || hit.Value.Node.Id == "file:" + relPath) continue;   // unresolved / ambiguous / self
            Edge(sourceId, hit.Value.Node.Id, EdgeRelationship.Mentions, hit.Value.Confidence, provenance: relPath);
        }
    }

    /// <summary>Resolve a file-like literal to a single repo file: an exact/unique-suffix relpath match is strong; a
    /// unique bare filename is weak; anything ambiguous (several files share the name) is dropped, never guessed.</summary>
    private static (GraphNode Node, double Confidence)? ResolveFile(
        string token, Dictionary<string, GraphNode> byRel, Dictionary<string, List<GraphNode>> byName)
    {
        if (byRel.TryGetValue(token, out var exact)) return (exact, GraphConfidence.Strong);

        if (token.Contains('/'))   // a path fragment → match it as a unique tail of some relpath
        {
            var suffix = byRel.Where(kv => kv.Key.EndsWith("/" + token, StringComparison.OrdinalIgnoreCase))
                              .Select(kv => kv.Value).Take(2).ToList();
            if (suffix.Count == 1) return (suffix[0], GraphConfidence.Strong);
            if (suffix.Count > 1) return null;   // ambiguous path fragment
        }

        var name = token.Contains('/') ? token[(token.LastIndexOf('/') + 1)..] : token;
        if (byName.TryGetValue(name, out var named) && named.Count == 1) return (named[0], GraphConfidence.Weak);
        return null;   // no match, or an ambiguous bare filename
    }

    private static void Index(Dictionary<string, List<GraphNode>> map, string name, GraphNode node)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (!map.TryGetValue(name, out var list)) map[name] = list = [];
        list.Add(node);
    }

    /// <summary>Resolve a bare name to a single declaration, scoring it by the confidence ladder — or null when
    /// it's ambiguous (several same-name declarations, none uniquely in this file), so we never emit a wrong edge.</summary>
    private static (GraphNode Node, double Confidence)? ResolveOne(
        Dictionary<string, List<GraphNode>> index, string name, string relPath)
    {
        if (!index.TryGetValue(name, out var c) || c.Count == 0) return null;
        if (c.Count == 1)
            return (c[0], c[0].FilePath == relPath ? GraphConfidence.NearCertain : GraphConfidence.Strong);
        var sameFile = c.Where(x => x.FilePath == relPath).ToList();
        return sameFile.Count == 1 ? (sameFile[0], GraphConfidence.Reasonable) : null;
    }

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────
    private CodeOutline? OutlineFor(string relPath, string fullPath)
    {
        if (_outlineCache.TryGetValue(relPath, out var cached)) return cached;
        var text = SnaplinkTargets.ReadText(fullPath);
        return OutlineFor(relPath, fullPath, text);
    }

    /// <summary>Outline overload for when the caller already has the file text (the code layer reads it once for both
    /// the outline and the relation extractor + the content hash).</summary>
    private CodeOutline? OutlineFor(string relPath, string fullPath, string? text)
    {
        if (_outlineCache.TryGetValue(relPath, out var cached)) return cached;
        var outline = text is null ? null : SnaplinkTargets.Outline(fullPath, text, Path.GetDirectoryName(fullPath));
        _outlineCache[relPath] = outline;
        return outline;
    }

    private void AddCodeNode(string id, string type, string label, string relPath, string? lang, string kind,
                             int line, int endLine, string ast, OutlineVisibility visibility)
    {
        var n = Node(id, type, label, file: relPath, language: lang, source: relPath);
        Meta(n, "kind", kind.ToLowerInvariant());
        Meta(n, "line", line.ToString());
        if (endLine > 0) Meta(n, "endLine", endLine.ToString());
        Meta(n, "ast", ast);
        Meta(n, "visibility", visibility.ToString().ToLowerInvariant());
    }

    /// <summary>Seeds this builder with a node of a graph it is changing, to be copied before it is written.</summary>
    private void Lend(GraphNode node)
    {
        _nodes[node.Id] = node;
        _lent.Add(node);
    }

    /// <summary>Seeds this builder with an edge of a graph it is changing, to be copied before it is written.</summary>
    private void Lend(GraphEdge edge)
    {
        _edges[(edge.Source, edge.Target, edge.Relationship)] = edge;
        _lent.Add(edge);
    }

    /// <summary>
    /// The node as this builder may write it: itself when the builder made it, else a copy that takes its place in the
    /// builder — the same copy however often it is asked for, so a caller still holding the original writes where the
    /// first did.
    /// </summary>
    private GraphNode ForWriting(GraphNode node)
    {
        if (!_lent.Contains(node)) return node;
        if (_copiesOf.TryGetValue(node, out var copy)) return copy;

        copy = node.Copy();
        _copiesOf[node] = copy;
        if (_nodes.TryGetValue(node.Id, out var held) && ReferenceEquals(held, node)) _nodes[node.Id] = copy;
        return copy;
    }

    private GraphEdge ForWriting((string, string, string) key, GraphEdge edge)
    {
        if (!_lent.Contains(edge)) return edge;
        return _edges[key] = edge.Copy();
    }

    private GraphHyperEdge ForWriting(string key, GraphHyperEdge hyper)
    {
        if (!_lent.Contains(hyper)) return hyper;
        return _hyperEdges[key] = hyper.Copy();
    }

    private GraphNode Node(string id, string type, string label, string? file = null, string? language = null,
                           string? source = null, double confidence = GraphConfidence.Extracted)
    {
        if (_nodes.TryGetValue(id, out var existing))
        {
            // First-wins on identity, but a later caller may know something the first did not. A snaplink
            // creates a file node before anything has read the file, so the .csproj a feature links to was
            // arriving language-less and staying that way — reading as "nothing parsed this" long after the
            // structured layer had in fact parsed it. Filling a blank is not overwriting a fact.
            var fillLanguage = string.IsNullOrEmpty(existing.Language) && !string.IsNullOrEmpty(language);
            var fillFile     = string.IsNullOrEmpty(existing.FilePath) && !string.IsNullOrEmpty(file);
            if (!fillLanguage && !fillFile) return existing;

            existing = ForWriting(existing);
            if (fillLanguage) existing.Language = language;
            if (fillFile) existing.FilePath = file;
            return existing;
        }
        var n = new GraphNode
        {
            Id = id,
            Type = type,
            Label = label,
            FilePath = file,
            Language = language,
            Source = source,
            Confidence = confidence,
        };
        _nodes[id] = n;
        return n;
    }

    private void Meta(GraphNode n, string key, string value)
    {
        if (n.Metadata?.ContainsKey(key) == true) return;
        (ForWriting(n).Metadata ??= new()).TryAdd(key, value);
    }

    private void Edge(string source, string target, string relationship,
                      double confidence = GraphConfidence.Extracted, string? provenance = null)
    {
        if (source == target) return;
        var key = (source, target, relationship);
        if (_edges.TryGetValue(key, out var e)) { ForWriting(key, e).Weight += 1; return; }
        _edges[key] = new GraphEdge
        {
            Source = source,
            Target = target,
            Relationship = relationship,
            Confidence = confidence,
            ProvenanceFile = provenance,
        };
    }

    /// <summary>Adds (or dedups by relationship + ordered endpoints) an n-ary hyperedge. A repeat bumps
    /// <see cref="GraphHyperEdge.Weight"/> and returns the existing instance (null only for a degenerate &lt;2-endpoint set).</summary>
    private GraphHyperEdge? HyperEdge(string relationship, List<HyperEndpoint> endpoints, double confidence, string? provenance)
    {
        if (endpoints.Count < 2) return null;
        var key = relationship + "|" + string.Join("|", endpoints.Select(p => p.Role + ":" + p.Node));
        if (_hyperEdges.TryGetValue(key, out var existing))
        {
            existing = ForWriting(key, existing);
            existing.Weight += 1;
            return existing;
        }
        var h = new GraphHyperEdge
        {
            Relationship = relationship,
            Endpoints = endpoints,
            Confidence = confidence,
            ProvenanceFile = provenance,
        };
        _hyperEdges[key] = h;
        return h;
    }

    /// <summary>A hyperedge's identity: its relationship and every endpoint in order.</summary>
    private static string HyperKey(string relationship, IEnumerable<HyperEndpoint> endpoints) =>
        relationship + "|" + string.Join("|", endpoints.Select(p => p.Role + ":" + p.Node));

    /// <summary>An absolute path under the code root → repo-relative, or null when it escapes it. Uses the code
    /// root because the paths passed here (resolved imports, csproj/sln references) originate from the enumerated
    /// source tree — relativizing them against a different root would make them escape and drop the edge.</summary>
    private string? ToRel(string fullPath)
    {
        try
        {
            if (!Path.IsPathRooted(fullPath)) return null;
            var rel = Path.GetRelativePath(_codeRoot, fullPath).Replace('\\', '/');
            return rel.StartsWith("../", StringComparison.Ordinal) ? null : rel;
        }
        catch { return null; }
    }
}
