using System.Text;

namespace Nexaflow.Features.WindowsApps.Models;

/// <summary>
/// What the assistant is told about the installed apps: the page's context (the selection, or the names loaded), one app's
/// details, and every name. Read-only words over the scan; the page decides which to give and when.
/// </summary>
public static class InstalledAppsReport
{
    /// <summary>How many names the page's context carries before it says how many more there are.</summary>
    public const int NamesInContext = 200;

    public static string Context(IReadOnlyList<InstalledApp> selected, IReadOnlyList<InstalledApp> all, bool scanning)
    {
        if (selected.Count > 0)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Installed apps — {selected.Count} selected:");
            foreach (var a in selected)
                sb.AppendLine($"  • {a.Name}{(string.IsNullOrEmpty(a.Version) ? "" : $" {a.Version}")}"
                              + $"{(string.IsNullOrEmpty(a.Publisher) ? "" : $" — {a.Publisher}")}");
            return sb.ToString().TrimEnd();
        }

        if (scanning) return "Installed applications: still scanning…";
        if (all.Count == 0) return "Installed applications: none found.";

        var names = all.Take(NamesInContext).Select(a => a.Name);
        var more  = all.Count > NamesInContext ? $" (+{all.Count - NamesInContext} more)" : "";
        return $"{all.Count} installed applications: {string.Join(", ", names)}{more}";
    }

    /// <summary>The app called <paramref name="name"/>, ignoring case — or, failing that, the first whose name holds it.</summary>
    public static InstalledApp? Find(IReadOnlyList<InstalledApp> all, string name) =>
        all.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))
        ?? all.FirstOrDefault(a => a.Name.Contains(name, StringComparison.OrdinalIgnoreCase));

    public static string Details(InstalledApp a)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Name: {a.Name}");
        sb.AppendLine($"Publisher: {a.Publisher ?? InstalledAppText.Missing}");
        sb.AppendLine($"Version: {a.Version ?? InstalledAppText.Missing}");
        sb.AppendLine($"Installed: {InstalledAppText.InstallDate(a)}");
        sb.AppendLine($"Size: {InstalledAppText.Size(a.SizeBytes)}");
        sb.AppendLine($"Source: {InstalledAppText.Source(a)}");
        sb.AppendLine($"Location: {a.InstallLocation ?? InstalledAppText.Missing}");
        return sb.ToString().TrimEnd();
    }

    /// <summary>Every name, one a line, in the reader's alphabetical order.</summary>
    public static string Names(IReadOnlyList<InstalledApp> all) =>
        string.Join("\n", all.Select(a => a.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));
}
