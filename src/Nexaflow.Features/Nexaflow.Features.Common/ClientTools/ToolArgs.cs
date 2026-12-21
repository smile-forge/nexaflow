using System.Text.Json.Nodes;

namespace Nexaflow.Features.Common.ClientTools;

/// <summary>
/// Tolerant readers for the loosely-typed <see cref="JsonObject"/> arguments the model emits for a
/// client tool. Shared so every feature reads tool arguments the same forgiving way (typed value
/// first, then string/number coercion) instead of re-implementing it per feature.
/// </summary>
public static class ToolArgs
{
    /// <summary>First present, non-blank argument among <paramref name="keys"/>, read as a trimmed string.</summary>
    public static string? Str(JsonObject args, params string[] keys)
    {
        foreach (var k in keys)
            if (args.TryGetPropertyValue(k, out var n) && n is not null)
            {
                var s = n is JsonValue v && v.TryGetValue<string>(out var sv) ? sv : n.ToString();
                if (!string.IsNullOrWhiteSpace(s)) return s.Trim();
            }
        return null;
    }

    /// <summary>First present argument among <paramref name="keys"/>, read as a RAW (untrimmed) string —
    /// for content-setting tools where leading/trailing whitespace and newlines are significant (e.g.
    /// replacing a whole document). Unlike <see cref="Str"/>, it never trims or skips a blank value.</summary>
    public static string? Raw(JsonObject args, params string[] keys)
    {
        foreach (var k in keys)
            if (args.TryGetPropertyValue(k, out var n) && n is not null)
                return n is JsonValue v && v.TryGetValue<string>(out var sv) ? sv : n.ToString();
        return null;
    }

    /// <summary>Reads a boolean (JSON bool or "true"/"false" string); <paramref name="fallback"/> if absent/invalid.</summary>
    public static bool Bool(JsonObject args, string key, bool fallback = false)
    {
        if (args.TryGetPropertyValue(key, out var n) && n is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<string>(out var s) && bool.TryParse(s, out var bs)) return bs;
        }
        return fallback;
    }

    /// <summary>Reads a boolean (JSON bool or "true"/"false" string); null where it is not given or is neither — for tools whose options change only when given.</summary>
    public static bool? BoolOrNull(JsonObject args, string key)
    {
        if (args.TryGetPropertyValue(key, out var n) && n is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<string>(out var s) && bool.TryParse(s, out var bs)) return bs;
        }
        return null;
    }

    /// <summary>Reads an integer (JSON number or numeric string); <paramref name="fallback"/> if absent/invalid.</summary>
    public static int Int(JsonObject args, string key, int fallback)
        => IntOrNull(args, key) ?? fallback;

    /// <summary>Reads an integer (JSON number or numeric string); null if absent/invalid — for tools
    /// where "not given" means something different from any default.</summary>
    public static int? IntOrNull(JsonObject args, string key)
    {
        if (args.TryGetPropertyValue(key, out var n) && n is JsonValue v)
        {
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<double>(out var d)) return (int)d;
            if (v.TryGetValue<string>(out var s) && int.TryParse(s, out var p)) return p;
        }
        return null;
    }

    /// <summary>A number argument, given as a number or as invariant text; null where it is not given or is not a number.</summary>
    public static double? DoubleOrNull(JsonObject args, string key)
    {
        if (args.TryGetPropertyValue(key, out var n) && n is JsonValue v)
        {
            // A value built in code keeps its own type, so a whole number arrives as an int, not a double.
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<float>(out var f)) return f;
            if (v.TryGetValue<decimal>(out var m)) return (double)m;
            if (v.TryGetValue<string>(out var s)
                && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p)) return p;
        }
        return null;
    }
}
