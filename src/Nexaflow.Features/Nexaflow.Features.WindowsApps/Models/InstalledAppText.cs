using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.WindowsApps.Models;

/// <summary>
/// How an installed app's facts read — in the list's cells, in the Advanced options pane, and in what the assistant is told —
/// so the three always say the same thing. A fact the app did not report reads as a dash.
/// </summary>
public static class InstalledAppText
{
    public const string Missing = "—";

    public static string InstallDate(InstalledApp app) => app.InstallDate?.ToString("yyyy-MM-dd") ?? Missing;

    /// <summary>A size of nothing is one nobody reported, so it reads as the dash rather than "0 B".</summary>
    public static string Size(long? bytes) => bytes is { } b && b > 0 ? SizeFormatter.FormatBytes(b) : Missing;

    public static string Source(InstalledApp app) => app.IsStore ? "Store" : "Win32";
}
