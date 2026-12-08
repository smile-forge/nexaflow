namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// The rules a workspace's list of backlog statuses keeps before it can be saved: at least one status, every label filled
/// in and unlike every other (ignoring case and surrounding space), and exactly one terminal "cancelled" state. A status
/// added to the list is given a key no other status has, and a label it does not repeat.
/// </summary>
public static class BacklogStatusRules
{
    /// <summary>For each of <paramref name="labels"/>, whether it breaks the rules: blank, or the same as another's.</summary>
    public static bool[] LabelFaults(IReadOnlyList<string?> labels)
    {
        var uses = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var label in labels)
        {
            var trimmed = (label ?? string.Empty).Trim();
            if (trimmed.Length > 0) uses[trimmed] = uses.GetValueOrDefault(trimmed) + 1;
        }

        return [.. labels.Select(label =>
        {
            var trimmed = (label ?? string.Empty).Trim();
            return trimmed.Length == 0 || uses[trimmed] > 1;
        })];
    }

    /// <summary>Whether statuses with these labels, <paramref name="terminalCount"/> of them marked as the cancelled state,
    /// can be saved.</summary>
    public static bool CanSave(IReadOnlyList<string?> labels, int terminalCount) =>
        labels.Count > 0 && terminalCount == 1 && !LabelFaults(labels).Any(fault => fault);

    /// <summary>A key made from <paramref name="seed"/> that none of <paramref name="taken"/> is: its slug, or the slug
    /// numbered from 2.</summary>
    public static string UniqueKey(string seed, IReadOnlyCollection<string> taken)
    {
        var key = Slug(seed);
        if (!taken.Contains(key)) return key;
        for (var i = 2; ; i++)
        {
            var candidate = $"{key}-{i}";
            if (!taken.Contains(candidate)) return candidate;
        }
    }

    /// <summary><paramref name="seed"/>, or it numbered from 2, so it is not one of <paramref name="taken"/> ignoring case.</summary>
    public static string UniqueLabel(string seed, IReadOnlyCollection<string> taken)
    {
        bool Free(string label) => !taken.Any(t => string.Equals(t, label, StringComparison.OrdinalIgnoreCase));

        if (Free(seed)) return seed;
        for (var i = 2; ; i++)
        {
            var candidate = $"{seed} {i}";
            if (Free(candidate)) return candidate;
        }
    }

    /// <summary><paramref name="text"/> lower-cased, with every run of what is not a letter or a digit made one dash, and
    /// "status" for text with nothing else left.</summary>
    public static string Slug(string text)
    {
        var chars = text.Trim().ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var slug  = new string(chars).Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        return slug.Length == 0 ? "status" : slug;
    }
}
