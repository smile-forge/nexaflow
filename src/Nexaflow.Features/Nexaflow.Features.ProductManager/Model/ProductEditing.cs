using System.Text;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Graph.Store;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.Model;

/// <summary>What taking a snapshot came to: an error to show, or a notice to say it was taken.</summary>
public sealed record SnapshotOutcome(string? Error, string? Notice)
{
    public bool Taken => Error is null;
}

/// <summary>
/// One product, as the Product page edits it: the version shown (the live, editable <b>Current</b> or a frozen snapshot),
/// the tree of that version, and every change the page makes to it — nodes added, renamed, wrapped, re-parented, removed;
/// statuses and concerns; the snapshot and settings work. What none of it needs is a view, so none of it is in the page's
/// view-model, which only asks for it and shows what it answers.
/// </summary>
/// <remarks>
/// Every change saves the tree at once (snapshots are read-only, so a change asked of one does nothing). The page watches
/// the file it writes, so it remembers how the file stood after its own save: <see cref="IsOwnWrite"/> tells a change that
/// came back from this page's save from somebody else's.
/// </remarks>
public sealed class ProductEditing
{
    /// <summary>The id the product itself goes by where a node id is expected — the sunburst's centre and the restructure
    /// tree's top row.</summary>
    public const string RootSentinel = "__product__";

    private const string DefaultExportDir = "docs/product";

    private readonly ProductStore _store;
    private readonly ProductGit _git;
    private FileStamp _treeWritten;

    public ProductEditing(ProductStore store, ProductGit git, string root)
    {
        _store = store;
        _git   = git;
        Root   = root;
    }

    /// <summary>The folder the product is — the one its <c>.product/</c> sits in.</summary>
    public string Root { get; }

    public ProductStore Store => _store;

    /// <summary>The tree of the version shown.</summary>
    public ProductState State { get; private set; } = new();

    /// <summary>The snapshot shown, or null on Current.</summary>
    public ProductSnapshot? Snapshot { get; private set; }

    /// <summary>The version shown: <see cref="ProductStore.CurrentVersion"/> or a snapshot's version.</summary>
    public string Version { get; private set; } = ProductStore.CurrentVersion;

    /// <summary>Where snapshots are exported, relative to the product's folder.</summary>
    public string ExportDir { get; private set; } = DefaultExportDir;

    /// <summary>Only Current is edited; a snapshot is frozen.</summary>
    public bool IsEditable => Version == ProductStore.CurrentVersion;

    /// <summary>The product's name — its own, or its folder's when it was never given one.</summary>
    public string ProductName => string.IsNullOrWhiteSpace(State.Product.Product)
        ? ProductStore.NameOfRoot(Root)
        : State.Product.Product;

    /// <summary>Whether tree.json still stands as this page last wrote it — a change to it that is this page's own.</summary>
    public bool IsOwnWrite() => _store.TreeStamp() == _treeWritten;

    /// <summary>
    /// Reads <paramref name="version"/>. A snapshot that has gone (deleted elsewhere) falls back to Current, which
    /// <see cref="Version"/> then says.
    /// </summary>
    public void Load(string version)
    {
        var live = _store.Load();
        ExportDir = string.IsNullOrWhiteSpace(live.Product.ExportDir) ? DefaultExportDir : live.Product.ExportDir;

        if (version != ProductStore.CurrentVersion && _store.LoadSnapshot(ExportDir, version) is { } snapshot)
        {
            Version  = version;
            Snapshot = snapshot;
            State    = new ProductState { Product = snapshot.Product, Nodes = snapshot.Nodes };
            return;
        }

        Version  = ProductStore.CurrentVersion;
        Snapshot = null;
        State    = live;
    }

    /// <summary>Every version there is to show: Current, then each snapshot in the export folder.</summary>
    public IReadOnlyList<string> Versions() =>
        [ProductStore.CurrentVersion, .. _store.ListSnapshots(ExportDir).Select(s => s.Version)];

    public ProductNode? Node(string? id) => id is not null && State.Nodes.TryGetValue(id, out var node) ? node : null;

    public bool Contains(string? id) => id is not null && State.Nodes.ContainsKey(id);

    /// <summary>Whether a node has children still in the tree — a parent, whose status is rolled up from them.</summary>
    public bool HasChildren(string id) => Node(id)?.Children.Any(State.Nodes.ContainsKey) == true;

    // ── Nodes ────────────────────────────────────────────────────────────────

    /// <summary>A new node titled <paramref name="title"/> under <paramref name="parentId"/> (null or the root sentinel: top
    /// level), carrying the product's default concerns. Its id, or null when nothing was added.</summary>
    public string? AddNode(string? parentId, string title)
    {
        if (!IsEditable || string.IsNullOrWhiteSpace(title)) return null;
        var parent = parentId is null or RootSentinel ? null : parentId;

        var id = UniqueId(Slug(title));
        State.Nodes[id] = NewNode(title, parent);
        if (Node(parent) is { } p) p.Children.Add(id);
        Save();
        return id;
    }

    public bool Rename(string id, string title)
    {
        if (!IsEditable || string.IsNullOrWhiteSpace(title) || Node(id) is not { } node) return false;
        node.Title = title.Trim();
        Save();
        return true;
    }

    /// <summary>Edits one field of a node — <paramref name="edit"/> writes it — and saves.</summary>
    public bool Edit(string id, Action<ProductNode> edit)
    {
        if (!IsEditable || Node(id) is not { } node) return false;
        edit(node);
        Save();
        return true;
    }

    /// <summary>Wraps <paramref name="id"/> in a new parent between it and its parent. The new node's id, or null.</summary>
    public string? InsertParentAbove(string id, string title)
    {
        if (!IsEditable || string.IsNullOrWhiteSpace(title) || Node(id) is not { } node) return null;

        var parentId = node.Parent;
        var newId = UniqueId(Slug(title));
        var wrapper = NewNode(title, parentId);
        wrapper.Children = [id];
        State.Nodes[newId] = wrapper;

        if (Node(parentId) is { } parent)
        {
            var at = parent.Children.IndexOf(id);
            if (at >= 0) parent.Children[at] = newId; else parent.Children.Add(newId);
        }
        node.Parent = newId;
        Save();
        return newId;
    }

    /// <summary>Removes a node and everything under it. True when it was there to remove.</summary>
    public bool DeleteSubtree(string id)
    {
        if (!IsEditable || id == RootSentinel || !Contains(id)) return false;
        ProductTreeOps.Remove(State, id, recursive: true);
        Save();
        return true;
    }

    public bool CanPromote(string id) => ProductTreeOps.CanPromote(State, id);
    public bool CanDemote(string id)  => ProductTreeOps.CanDemote(State, id);

    /// <summary>Outdent: the node becomes a sibling of its parent.</summary>
    public bool Promote(string id) => IsEditable && Saved(ProductTreeOps.Promote(State, id));

    /// <summary>Indent: the node moves under its previous sibling.</summary>
    public bool Demote(string id) => IsEditable && Saved(ProductTreeOps.Demote(State, id));

    /// <summary>Moves <paramref name="id"/> under <paramref name="newParentId"/> (null or the root sentinel: top level);
    /// refused when it would make a cycle.</summary>
    public bool Reparent(string id, string? newParentId)
    {
        if (newParentId == RootSentinel) newParentId = null;
        return IsEditable && Saved(ProductTreeOps.Reparent(State, id, newParentId));
    }

    /// <summary>Sets a node's status, cascading it down its subtree as <see cref="ProductTreeOps.CascadeStatus"/> does.</summary>
    public bool SetStatus(string id, Status status)
    {
        if (!IsEditable || !Contains(id)) return false;
        ProductTreeOps.CascadeStatus(State, id, status);
        Save();
        return true;
    }

    // ── Concerns ─────────────────────────────────────────────────────────────

    /// <summary>The concerns the product defines that <paramref name="id"/> does not carry yet.</summary>
    public IReadOnlyList<string> AddableConcerns(string id) =>
        Node(id) is { } node
            ? [.. State.Product.Concerns.Select(c => c.Name).Where(name => node.Concerns?.Any(l => l.Tag == name) != true)]
            : [];

    public bool AddConcern(string id, string? tag)
    {
        var name = tag?.Trim();
        if (!IsEditable || Node(id) is not { } node || string.IsNullOrWhiteSpace(name)) return false;
        node.Concerns ??= [];
        if (node.Concerns.Any(c => c.Tag == name)) return false;
        node.Concerns.Add(new ConcernLink { Tag = name, Status = Status.Should });
        Save();
        return true;
    }

    public bool RemoveConcern(string id, ConcernLink concern)
    {
        if (!IsEditable || Node(id) is not { } node || node.Concerns?.Remove(concern) != true) return false;
        if (node.Concerns is { Count: 0 }) node.Concerns = null;
        Save();
        return true;
    }

    // ── Snapshots and settings ───────────────────────────────────────────────

    /// <summary>
    /// Exports the live tree as snapshot <paramref name="version"/> (its JSON and a PRODUCT.md), and — in a git repository —
    /// commits both and tags the commit. Refused for an empty name, for "Current", and for a tag that already exists.
    /// </summary>
    public SnapshotOutcome TakeSnapshot(string version, DateTime now)
    {
        version = version.Trim();
        if (version.Length == 0 || string.Equals(version, ProductStore.CurrentVersion, StringComparison.OrdinalIgnoreCase))
            return new SnapshotOutcome(Str.Get("ProductManager.Error.EnterVersion"), null);
        if (_git.IsRepo && _git.HasTag(version))
            return new SnapshotOutcome(Str.Format("ProductManager.Error.TagExistsFormat", version), null);

        var live = _store.Load();   // a snapshot always captures the live Current state
        var date = now.ToString("yyyy-MM-dd");
        var snap = new ProductSnapshot { Version = version, Date = date, Product = live.Product, Nodes = live.Nodes };
        if (_git.IsRepo) snap.Tag = version;

        var jsonPath = _store.WriteSnapshot(ExportDir, snap);
        var mdPath   = _store.WriteExportText(ExportDir, "PRODUCT.md", ProductMarkdown.Render(live, version, date));

        if (!_git.IsRepo) return new SnapshotOutcome(null, Str.Format("ProductManager.Notify.SnapshotExportedFormat", version, ExportDir));

        var (ok, err) = _git.CommitAndTag([jsonPath, mdPath], $"Product snapshot {version}", version);
        return new SnapshotOutcome(null, ok
            ? Str.Format("ProductManager.Notify.SnapshotTaggedFormat", version)
            : Str.Format("ProductManager.Notify.SnapshotGitFailedFormat", version, ExportDir, err));
    }

    public void DeleteSnapshot(string version) => _store.DeleteSnapshot(ExportDir, version);

    /// <summary>The live product's concern vocabulary, as Settings edits it.</summary>
    public IReadOnlyList<ConcernDef> ConcernVocabulary() => _store.Load().Product.Concerns;

    /// <summary>Saves the export folder and the concern vocabulary. False (and nothing saved) for an empty folder.</summary>
    public bool SaveSettings(string exportDir, IEnumerable<ConcernDef> concerns)
    {
        var dir = exportDir.Trim().Replace('\\', '/').Trim('/');
        if (dir.Length == 0) return false;

        var live = _store.Load();
        live.Product.ExportDir = dir;
        live.Product.Concerns  = [.. concerns];
        _store.SaveProduct(live.Product);
        ExportDir = dir;
        return true;
    }

    // ── Persistence ──────────────────────────────────────────────────────────

    /// <summary>Writes the tree (Current only — snapshots are frozen), remembering how the file stands after it.</summary>
    public void Save()
    {
        if (!IsEditable) return;
        _treeWritten = _store.SaveTree(State.Nodes);
    }

    private bool Saved(bool changed)
    {
        if (changed) Save();
        return changed;
    }

    private ProductNode NewNode(string title, string? parent)
    {
        var node = new ProductNode { Title = title.Trim(), Status = Status.Should, Parent = parent };
        var defaults = State.Product.Concerns.Where(c => c.IsDefault).Select(c => c.Name).ToList();
        if (defaults.Count > 0) node.Concerns = [.. defaults.Select(n => new ConcernLink { Tag = n, Status = Status.Should })];
        return node;
    }

    /// <summary>A node id from its title: lower-case letters and digits, runs of anything else one hyphen.</summary>
    public static string Slug(string title)
    {
        var sb = new StringBuilder(title.Length);
        foreach (var ch in title.Trim().ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) sb.Append(ch);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        return slug.Length == 0 ? "node" : slug;
    }

    private string UniqueId(string baseId)
    {
        if (!State.Nodes.ContainsKey(baseId)) return baseId;
        for (var n = 2; ; n++)
            if (!State.Nodes.ContainsKey($"{baseId}-{n}")) return $"{baseId}-{n}";
    }
}
