using System.Globalization;
using Nexaflow.IO.Common.Fonts;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// The fonts Office fetches for the signed-in user the first time a document names one that is not installed — its cloud fonts, Aptos,
/// David, Gulim and the like — which Word draws such a document in. Office keeps them a folder a family under
/// <c>%LOCALAPPDATA%\Microsoft\FontCache\&lt;version&gt;\CloudFonts</c>; the newest version's are the ones it draws from.
/// </summary>
public sealed class OfficeCloudFonts : IProgramFonts
{
    private static readonly string[] Kinds = [".ttf", ".otf", ".ttc"];

    public IReadOnlyList<string> Files()
    {
        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "FontCache");
        if (!Directory.Exists(cache)) return [];

        var newest = Directory.EnumerateDirectories(cache)
            .Select(version => (Folder: Path.Combine(version, "CloudFonts"), Number: int.TryParse(Path.GetFileName(version), NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1))
            .Where(version => version.Number >= 0 && Directory.Exists(version.Folder))
            .OrderByDescending(version => version.Number)
            .Select(version => version.Folder)
            .FirstOrDefault();
        if (newest is null) return [];

        return [.. Directory.EnumerateFiles(newest, "*", SearchOption.AllDirectories)
            .Where(file => Kinds.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)];
    }
}
