namespace Nexaflow.Features.WindowsRegistry.Model;

/// <summary>
/// The keys a "?" search found, in the order the walk found them, which one the page is on, and the value that made each
/// a hit — so stepping to a key also selects the row that matched rather than dropping the user at the top of a key with
/// forty values. Stepping wraps at either end.
/// </summary>
public sealed class RegistrySearchHits
{
    private RegistryKeyPath[] _keys = [];
    private readonly Dictionary<RegistryKeyPath, string?> _values = [];

    public int Count => _keys.Length;

    /// <summary>The index of the hit the page is on; -1 with none.</summary>
    public int Position { get; private set; } = -1;

    public RegistryKeyPath? Current => Position >= 0 ? _keys[Position] : null;

    /// <summary>A new search's hits, each with the value that matched (null when the key's own name did); on the first.</summary>
    public void Replace(IEnumerable<(RegistryKeyPath Key, string? ValueName)> hits)
    {
        _values.Clear();
        var keys = new List<RegistryKeyPath>();
        foreach (var (key, valueName) in hits)
        {
            keys.Add(key);
            _values[key] = valueName;
        }
        _keys    = [.. keys];
        Position = _keys.Length > 0 ? 0 : -1;
    }

    /// <summary>Narrows stepping to <paramref name="keys"/> — the ones an agent chose — keeping what matched in each; on the first.</summary>
    public void Narrow(IReadOnlyList<RegistryKeyPath> keys)
    {
        _keys    = [.. keys];
        Position = _keys.Length > 0 ? 0 : -1;
    }

    /// <summary>Moves <paramref name="delta"/> hits on, wrapping, and returns the hit now current; null with none.</summary>
    public RegistryKeyPath? Step(int delta)
    {
        if (_keys.Length == 0) return null;
        Position = ((Position + delta) % _keys.Length + _keys.Length) % _keys.Length;
        return _keys[Position];
    }

    /// <summary>The value that made <paramref name="key"/> a hit; null when its own name did, or it is not a hit.</summary>
    public string? ValueFor(RegistryKeyPath key) => _values.GetValueOrDefault(key);

    public void Clear()
    {
        _keys = [];
        _values.Clear();
        Position = -1;
    }
}
