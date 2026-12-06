namespace Nexaflow.Features.SystemInfo.Models;

/// <summary>
/// A <c>;</c>-delimited variable value — PATH, PATHEXT, PSModulePath — as the entries it lists, and the edits the entry
/// editor makes to it. Every edit takes the value and gives back the new one, so the value stays the one thing saved and
/// the entries are only ever read from it. Empty entries are kept: their place is part of the value.
/// </summary>
public static class EnvValueEntries
{
    /// <summary>What separates one entry from the next.</summary>
    public const char Separator = ';';

    /// <summary>Whether <paramref name="value"/> lists entries rather than holding one value.</summary>
    public static bool IsList(string value) => value.Contains(Separator);

    /// <summary>The entries <paramref name="value"/> lists, in order; none for an empty value.</summary>
    public static IReadOnlyList<string> Split(string value) => string.IsNullOrEmpty(value) ? [] : value.Split(Separator);

    /// <summary><paramref name="value"/> with <paramref name="entry"/> added at its end.</summary>
    public static string Append(string value, string entry) => Join([.. Split(value), entry]);

    /// <summary><paramref name="value"/> without the first entry equal to <paramref name="entry"/>; unchanged when it has none.</summary>
    public static string Remove(string value, string entry)
    {
        var entries = Split(value).ToList();
        return entries.Remove(entry) ? Join(entries) : value;
    }

    /// <summary><paramref name="value"/> with <paramref name="entry"/> one place earlier; unchanged when it is first or absent.</summary>
    public static string MoveUp(string value, string entry) => Move(value, entry, -1);

    /// <summary><paramref name="value"/> with <paramref name="entry"/> one place later; unchanged when it is last or absent.</summary>
    public static string MoveDown(string value, string entry) => Move(value, entry, +1);

    private static string Move(string value, string entry, int by)
    {
        var entries = Split(value).ToList();
        var from = entries.IndexOf(entry);
        var to = from + by;
        if (from < 0 || to < 0 || to >= entries.Count) return value;

        (entries[from], entries[to]) = (entries[to], entries[from]);
        return Join(entries);
    }

    private static string Join(IEnumerable<string> entries) => string.Join(Separator, entries);
}
