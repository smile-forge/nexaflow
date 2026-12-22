using Microsoft.Win32;
using Nexaflow.Features.WindowsRegistry.Model;

namespace Nexaflow.Features.WindowsRegistry.Services;

/// <summary>One value a key holds, as the registry hands it back: its name (<c>""</c> for the default), kind and data.</summary>
public readonly record struct RegistryValueEntry(string Name, RegistryValueKind Kind, object? Data);

/// <summary>
/// Reads what a key holds. A hive is read through its process-wide handle (<see cref="RegistryRoot.Key"/>), which is never
/// disposed; any other key is opened read-only for the one read and closed after it. A key that can't be opened — gone,
/// or denied — reads as empty rather than failing, which is what the tree, the value list and the AI tools all show.
/// </summary>
public static class RegistryKeyReader
{
    /// <summary>The key's subkey names, in the order the tree lists them.</summary>
    public static IReadOnlyList<string> SubKeyNames(RegistryKeyPath key) =>
        Read(key, k => (IReadOnlyList<string>)[.. k.GetSubKeyNames().Order(StringComparer.OrdinalIgnoreCase)], []);

    /// <summary>The keys beside <paramref name="key"/>, itself among them, in the order the tree lists them: the subkeys of the key above
    /// it — or, for a hive, the hives.</summary>
    public static IReadOnlyList<RegistryKeyPath> KeysBeside(RegistryKeyPath key) =>
        key.IsHive ? [.. RegistryRoot.All.Select(RegistryKeyPath.HiveOf)] : [.. SubKeyNames(key.Parent).Select(key.Sibling)];

    /// <summary>How many subkeys the key has — a count the registry keeps, so no huge hive's names are enumerated.</summary>
    public static int SubKeyCount(RegistryKeyPath key) => Read(key, k => k.SubKeyCount, 0);

    public static bool HasSubKeys(RegistryKeyPath key) => SubKeyCount(key) > 0;

    /// <summary>The values the key holds, environment variables left unexpanded; null when the key can't be read, so that
    /// is told apart from a key with no values.</summary>
    public static IReadOnlyList<RegistryValueEntry>? Values(RegistryKeyPath key) =>
        Read<IReadOnlyList<RegistryValueEntry>?>(key, k =>
        {
            var values = new List<RegistryValueEntry>();
            foreach (var name in k.GetValueNames())
                values.Add(new RegistryValueEntry(name, k.GetValueKind(name),
                    k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)));
            return values;
        }, null);

    /// <summary>The kind of the value called <paramref name="name"/>; null when the key holds none by that name.</summary>
    public static RegistryValueKind? ValueKind(RegistryKeyPath key, string name) =>
        Read<RegistryValueKind?>(key, k => k.GetValueNames().Contains(name) ? k.GetValueKind(name) : null, null);

    /// <summary>The value's data as a person edits it (<see cref="RegistryValueCodec.ToEditText"/>); empty when unreadable.</summary>
    public static string EditText(RegistryKeyPath key, string name, RegistryValueKind kind) =>
        Read(key, k => RegistryValueCodec.ToEditText(
            k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames), kind), "");

    private static T Read<T>(RegistryKeyPath key, Func<RegistryKey, T> read, T unreadable)
    {
        try
        {
            var opened = key.IsHive ? key.Root.Key : key.Root.Key.OpenSubKey(key.SubPath, writable: false);
            if (opened is null) return unreadable;
            try { return read(opened); }
            finally { if (!key.IsHive) opened.Dispose(); }
        }
        catch { return unreadable; }   // access denied, or the key went while it was read
    }
}
