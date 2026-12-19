namespace Nexaflow.Features.Web.Model;

/// <summary>The name a download is saved under: the site's own, made safe as a file name here, and made free in its folder.</summary>
public static class DownloadFileNames
{
    /// <summary>The name of a download the site gives none.</summary>
    public const string Unnamed = "download";

    /// <summary><paramref name="suggested"/> as a file name: no folder, no character a file name may not hold, no trailing dot.</summary>
    public static string Safe(string suggested)
    {
        // After the last separator, as a site writes one: Path.GetFileName would also take "a:" for a drive and drop it.
        var trimmed = suggested.Trim();
        var name    = trimmed[(trimmed.LastIndexOfAny(['/', '\\']) + 1)..];
        var invalid = Path.GetInvalidFileNameChars();
        var safe    = new string([.. name.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c)]).Trim().TrimEnd('.');
        return safe.Length > 0 ? safe : Unnamed;
    }

    /// <summary>
    /// A path in <paramref name="folder"/> for <paramref name="suggested"/> that <paramref name="taken"/> says is free, as a browser
    /// names a second copy: <c>report.pdf</c>, then <c>report (1).pdf</c>, <c>report (2).pdf</c>.
    /// </summary>
    public static string Free(string folder, string suggested, Func<string, bool> taken)
    {
        var name = Safe(suggested);
        var path = Path.Combine(folder, name);
        if (!taken(path)) return path;

        var stem      = Path.GetFileNameWithoutExtension(name);
        var extension = Path.GetExtension(name);
        for (var copy = 1; ; copy++)
        {
            var next = Path.Combine(folder, $"{stem} ({copy}){extension}");
            if (!taken(next)) return next;
        }
    }
}
