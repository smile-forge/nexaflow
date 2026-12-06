using Nexaflow.Features.WindowsRegistry.Services;

namespace Nexaflow.Features.WindowsRegistry.Model;

/// <summary>
/// A key's address: the hive it is under and its path below that hive, <c>""</c> for the hive itself. Every place the
/// feature splits, joins or compares a key path does it here, the registry's way — '\'-separated and case-insensitive —
/// so the tree, the breadcrumb, a tab's parameters, a pin and a search hit all name a key alike.
/// </summary>
public readonly struct RegistryKeyPath : IEquatable<RegistryKeyPath>
{
    private readonly string? _subPath;

    public RegistryKeyPath(RegistryRoot root, string subPath)
    {
        Root     = root;
        _subPath = subPath.Trim('\\');
    }

    /// <summary>The hive <paramref name="root"/> itself.</summary>
    public static RegistryKeyPath HiveOf(RegistryRoot root) => new(root, "");

    public RegistryRoot Root { get; }

    /// <summary>The path below the hive, e.g. <c>Software\Foo</c>; empty for the hive.</summary>
    public string SubPath => _subPath ?? "";

    public bool IsHive => SubPath.Length == 0;

    /// <summary>The path with its hive's token, e.g. <c>HKCU\Software\Foo</c>, or just <c>HKCU</c> — the form tab
    /// parameters, <c>reg.exe</c> and search ids carry.</summary>
    public string FullPath => IsHive ? Root.Token : $"{Root.Token}\\{SubPath}";

    /// <summary>The key's own name; empty for the hive.</summary>
    public string Leaf => IsHive ? "" : SubPath[(SubPath.LastIndexOf('\\') + 1)..];

    /// <summary>What a key is called where one word names it — a crumb, a pin, a file name: its own name, or the hive's token.</summary>
    public string Label => IsHive ? Root.Token : Leaf;

    /// <summary>The key above; the hive is its own parent.</summary>
    public RegistryKeyPath Parent =>
        new(Root, SubPath.LastIndexOf('\\') is var slash and >= 0 ? SubPath[..slash] : "");

    /// <summary>The key <paramref name="relative"/> below this one — a name, or a '\'-separated path of names.</summary>
    public RegistryKeyPath Child(string relative) =>
        IsHive ? new(Root, relative) : new(Root, $"{SubPath}\\{relative.Trim('\\')}");

    /// <summary>The key beside this one called <paramref name="name"/> — where a rename puts it.</summary>
    public RegistryKeyPath Sibling(string name) => Parent.Child(name);

    /// <summary>Whether this is <paramref name="ancestor"/> or a key somewhere below it.</summary>
    public bool IsAtOrBelow(RegistryKeyPath ancestor) =>
        Root == ancestor.Root
        && (ancestor.IsHive
            || string.Equals(SubPath, ancestor.SubPath, StringComparison.OrdinalIgnoreCase)
            || SubPath.StartsWith(ancestor.SubPath + "\\", StringComparison.OrdinalIgnoreCase));

    /// <summary>The names stepped through going down from <paramref name="ancestor"/> to this key; none when this is
    /// the ancestor, or is not below it.</summary>
    public IReadOnlyList<string> NamesBelow(RegistryKeyPath ancestor)
    {
        if (!IsAtOrBelow(ancestor) || SubPath.Length == ancestor.SubPath.Length) return [];
        var below = ancestor.IsHive ? SubPath : SubPath[(ancestor.SubPath.Length + 1)..];
        return below.Split('\\');
    }

    /// <summary><paramref name="ancestor"/>, then each key down to this one — a breadcrumb's keys.</summary>
    public IEnumerable<RegistryKeyPath> KeysFrom(RegistryKeyPath ancestor)
    {
        var key = ancestor;
        yield return key;
        foreach (var name in NamesBelow(ancestor))
            yield return key = key.Child(name);
    }

    /// <summary>
    /// Reads <c>HKCU\Software\Foo</c>, or the hive's full name (<c>HKEY_CURRENT_USER\Software\Foo</c>), into a key; false
    /// when it names no hive the viewer offers.
    /// </summary>
    public static bool TryParse(string? fullPath, out RegistryKeyPath key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(fullPath)) return false;

        var slash = fullPath.IndexOf('\\');
        var token = slash >= 0 ? fullPath[..slash] : fullPath;
        var root  = RegistryRoot.FromToken(token)
                    ?? RegistryRoot.All.FirstOrDefault(r => string.Equals(r.DisplayName, token, StringComparison.OrdinalIgnoreCase));
        if (root is null) return false;

        key = new RegistryKeyPath(root, slash >= 0 ? fullPath[(slash + 1)..] : "");
        return true;
    }

    /// <summary>Whether <paramref name="name"/> can name one key: not empty, and no '\', which would make it a path.</summary>
    public static bool IsValidName(string name) => name.Length > 0 && !name.Contains('\\');

    public bool Equals(RegistryKeyPath other) =>
        Root == other.Root && string.Equals(SubPath, other.SubPath, StringComparison.OrdinalIgnoreCase);

    public override bool Equals(object? obj) => obj is RegistryKeyPath other && Equals(other);

    public override int GetHashCode() =>
        HashCode.Combine(Root, StringComparer.OrdinalIgnoreCase.GetHashCode(SubPath));

    public static bool operator ==(RegistryKeyPath left, RegistryKeyPath right) => left.Equals(right);
    public static bool operator !=(RegistryKeyPath left, RegistryKeyPath right) => !left.Equals(right);

    public override string ToString() => FullPath;
}
