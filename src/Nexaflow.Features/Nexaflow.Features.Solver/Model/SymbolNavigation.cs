using Nexaflow.Features.Solver.Palette;

namespace Nexaflow.Features.Solver.Model;

/// <summary>
/// Where the symbol navigator stands in the LaTeX tree, and what it shows there: the categories at the top, a category's groups
/// one level in, and the symbols themselves at the bottom — one ring of <see cref="Slots"/> positions at a time.
/// <para>
/// It holds the path down from the categories rather than a parent pointer, which is what makes stepping up and jumping to a
/// breadcrumb exact. Empty means the top ring. A position is reported by id: a group's own id opens it, and
/// <c>owner#slot</c> names the symbol at that slot of a group's keys — the ring makes no distinction between drilling and typing,
/// so neither does the id.
/// </para>
/// </summary>
public sealed class SymbolNavigation
{
    private readonly IReadOnlyList<PaletteGroup> _categories;
    private readonly Func<string> _topLabel;
    private readonly List<PaletteGroup> _path = [];

    /// <summary>A navigator over <paramref name="categories"/>, <paramref name="slots"/> positions to a ring, whose top reads <paramref name="topLabel"/>.</summary>
    public SymbolNavigation(IReadOnlyList<PaletteGroup> categories, int slots, Func<string> topLabel)
    {
        _categories = categories;
        Slots = slots;
        _topLabel = topLabel;
    }

    /// <summary>How many positions a ring holds; a level with fewer is padded with gaps, so the shape never moves.</summary>
    public int Slots { get; }

    /// <summary>The positions of the ring it stands on, exactly <see cref="Slots"/> of them.</summary>
    public IReadOnlyList<PaletteTile> Tiles
    {
        get
        {
            if (_path.Count == 0) return Fill([.. _categories.Select(Tile)]);

            var here = _path[^1];
            return here.Children.Count > 0
                ? Fill([.. here.Children.Select(Tile)])
                : Fill([.. here.Keys.Select((key, i) => Tile(here.Id, key, i))]);
        }
    }

    /// <summary>What the centre reads — where it stands.</summary>
    public string CentreLabel => _path.Count > 0 ? _path[^1].Label : _topLabel();

    /// <summary>Whether the centre can step back up.</summary>
    public bool CanGoUp => _path.Count > 0;

    /// <summary>The trail from the top to where it stands, one step per level, the last of them where it already is.</summary>
    public IReadOnlyList<PaletteCrumb> Crumbs
    {
        get
        {
            var crumbs = new List<PaletteCrumb>(_path.Count + 1) { new(_topLabel(), 0, _path.Count == 0) };
            for (var i = 0; i < _path.Count; i++)
                crumbs.Add(new PaletteCrumb(_path[i].Label, i + 1, i == _path.Count - 1));
            return crumbs;
        }
    }

    /// <summary>Opens the group <paramref name="id"/> names, a level deeper. False when it names no group.</summary>
    public bool Open(string id)
    {
        if (Find(id) is not { } group) return false;
        _path.Add(group);
        return true;
    }

    /// <summary>The symbol <paramref name="id"/> names (<c>owner#slot</c>), or null when it names none.</summary>
    public PaletteKey? SymbolAt(string id)
    {
        var mark = id.IndexOf('#');
        if (mark < 0) return null;
        if (Find(id[..mark]) is not { } owner) return null;
        if (!int.TryParse(id[(mark + 1)..], out var slot) || slot < 0 || slot >= owner.Keys.Count) return null;

        var key = owner.Keys[slot];
        return key.IsBlank ? null : key;
    }

    /// <summary>Steps back up a level. False at the top.</summary>
    public bool Up()
    {
        if (_path.Count == 0) return false;
        _path.RemoveAt(_path.Count - 1);
        return true;
    }

    /// <summary>Jumps straight to the level <paramref name="depth"/> steps down. False for nonsense, or where it already stands.</summary>
    public bool GoTo(int depth)
    {
        if (depth < 0 || depth >= _path.Count) return false;
        _path.RemoveRange(depth, _path.Count - depth);
        return true;
    }

    private PaletteGroup? Find(string id)
    {
        foreach (var category in _categories)
            if (category.Find(id) is { } group) return group;
        return null;
    }

    private IReadOnlyList<PaletteTile> Fill(List<PaletteTile> tiles)
    {
        while (tiles.Count < Slots) tiles.Add(PaletteTile.Gap);
        return tiles;
    }

    private static PaletteTile Tile(PaletteGroup group) => new(group.Id, group.Label, group.Label, true, null);

    private static PaletteTile Tile(string ownerId, PaletteKey key, int slot)
        => key.IsBlank ? PaletteTile.Gap : new PaletteTile($"{ownerId}#{slot}", key.Label, key.Tooltip, false, key);
}
