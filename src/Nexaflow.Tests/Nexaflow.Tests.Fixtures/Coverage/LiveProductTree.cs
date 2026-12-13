using System.Text.Json;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// The live product tree, <c>.product/tree.json</c>: in this checkout, or — in a linked worktree, which has none of its own — in
/// the main checkout the worktree belongs to, as nfi finds it. The folder is gitignored, so a clean CI checkout has no tree, and
/// a guard reading it holds only where it is.
/// </summary>
public sealed class LiveProductTree
{
    private readonly Dictionary<string, (string Title, IReadOnlyList<string> Children, IReadOnlyList<string> Assemblies)> _nodes;

    private LiveProductTree(Dictionary<string, (string, IReadOnlyList<string>, IReadOnlyList<string>)> nodes) => _nodes = nodes;

    /// <summary>The tree, or null where there is none.</summary>
    public static LiveProductTree? TryLoad()
    {
        if (Locate() is not { } path) return null;
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var nodes = new Dictionary<string, (string, IReadOnlyList<string>, IReadOnlyList<string>)>(StringComparer.Ordinal);
        foreach (var node in document.RootElement.GetProperty("nodes").EnumerateObject())
        {
            var title = node.Value.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            IReadOnlyList<string> children = node.Value.TryGetProperty("children", out var c) && c.ValueKind == JsonValueKind.Array
                ? [.. c.EnumerateArray().Select(child => child.GetString()).OfType<string>()]
                : [];
            IReadOnlyList<string> assemblies = node.Value.TryGetProperty("snaplinks", out var s) && s.ValueKind == JsonValueKind.Array
                ? [.. s.EnumerateArray()
                       .Select(link => link.TryGetProperty("doc", out var d) ? d.GetString() : null)
                       .OfType<string>()
                       .Where(doc => doc.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                       .Select(doc => Path.GetFileNameWithoutExtension(doc.Replace('\\', '/')))]
                : [];
            nodes[node.Name] = (title, children, assemblies);
        }
        return new LiveProductTree(nodes);
    }

    /// <summary>Whether the tree has a node <paramref name="id"/>.</summary>
    public bool Has(string id) => _nodes.ContainsKey(id);

    /// <summary>The node's title.</summary>
    public string TitleOf(string id) => _nodes.TryGetValue(id, out var node) ? node.Title : "";

    /// <summary>The node's children, in the tree's order; none for a node the tree lacks.</summary>
    public IReadOnlyList<string> ChildrenOf(string id) => _nodes.TryGetValue(id, out var node) ? [.. node.Children.Where(Has)] : [];

    /// <summary>The assemblies the node links: the name of each project file among its snaplinks — a feature's node links its own.</summary>
    public IReadOnlyList<string> AssembliesOf(string id) => _nodes.TryGetValue(id, out var node) ? node.Assemblies : [];

    /// <summary>The leaves under <paramref name="id"/>, or the node itself when it has no children.</summary>
    public IEnumerable<string> LeavesUnder(string id)
        => ChildrenOf(id) is { Count: > 0 } children ? children.SelectMany(LeavesUnder) : [id];

    /// <summary>Every node under <paramref name="id"/>, at any depth.</summary>
    public IEnumerable<string> DescendantsOf(string id) => ChildrenOf(id).SelectMany(child => DescendantsOf(child).Prepend(child));

    private static string? Locate()
    {
        var root = TestSampleData.RepoRoot;
        var here = Path.Combine(root, ".product", "tree.json");
        if (File.Exists(here)) return here;

        // A linked worktree's .git is a file naming its folder under the main checkout's .git/worktrees/.
        var marker = Path.Combine(root, ".git");
        if (!File.Exists(marker)) return null;
        var line = File.ReadLines(marker).FirstOrDefault(l => l.StartsWith("gitdir:", StringComparison.Ordinal));
        if (line is null) return null;
        var gitDir  = Path.GetFullPath(Path.Combine(root, line["gitdir:".Length..].Trim()));
        var mainGit = Path.GetFullPath(Path.Combine(gitDir, "..", ".."));
        var main    = Path.Combine(Path.GetDirectoryName(mainGit)!, ".product", "tree.json");
        return File.Exists(main) ? main : null;
    }
}
