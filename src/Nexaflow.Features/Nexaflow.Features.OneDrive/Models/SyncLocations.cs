using Nexaflow.Features.OneDrive.Services;

namespace Nexaflow.Features.OneDrive.Models;

/// <summary>
/// How what is found on this machine and what the user's settings say make the list of <see cref="SyncLocation"/>s, and how an
/// edited list is written back. This PC and the Options page both read it here, so the two never disagree about what is listed
/// or what it is called.
/// </summary>
public static class SyncLocations
{
    private const string AddedIdPrefix = "onedrive.custom.";

    /// <summary>
    /// Every location: the accounts <paramref name="detector"/> finds, in registry order, then the folders the user added.
    /// Hidden ones are included, marked not shown. A machine without OneDrive is the normal case, never a failure.
    /// </summary>
    public static IReadOnlyList<SyncLocation> Read(OneDriveDetector detector, OneDriveConfig config)
    {
        IReadOnlyList<SyncAccount> detected;
        try { detected = detector.Detect(); }
        catch { detected = []; }
        return Merge(detected, config);
    }

    /// <summary>
    /// <paramref name="detected"/> with the user's renames and hides, followed by the folders they added. An override is keyed
    /// on the account's id, never its name; one for an account no longer found is ignored rather than resurrecting a row. An
    /// added folder missing its id or its path is left out rather than listed broken.
    /// </summary>
    public static IReadOnlyList<SyncLocation> Merge(IReadOnlyList<SyncAccount> detected, OneDriveConfig config)
    {
        var locations = new List<SyncLocation>(detected.Count + config.Custom.Count);

        foreach (var account in detected)
        {
            var over = config.Overrides.FirstOrDefault(
                o => string.Equals(o.Id, account.Id, StringComparison.OrdinalIgnoreCase));

            locations.Add(new SyncLocation(
                Id:           account.Id,
                FolderPath:   account.FolderPath,
                DefaultLabel: account.Label,
                IsDetected:   true,
                Label:        string.IsNullOrWhiteSpace(over?.Label) ? account.Label : over.Label,
                Shown:        over is not { Hidden: true }));
        }

        foreach (var entry in config.Custom)
        {
            if (string.IsNullOrWhiteSpace(entry.Id) || string.IsNullOrWhiteSpace(entry.FolderPath)) continue;

            locations.Add(new SyncLocation(
                Id:           entry.Id,
                FolderPath:   entry.FolderPath,
                DefaultLabel: NameOf(entry.FolderPath),
                IsDetected:   false,
                Label:        entry.Label ?? string.Empty,
                Shown:        !entry.Hidden));
        }

        return locations;
    }

    /// <summary>
    /// Writes <paramref name="locations"/> back into <paramref name="config"/>. A detected account is recorded only where the
    /// user departed from what was found (storing a no-op override for every account would hide a later change to the detected
    /// name); an added folder is recorded whole.
    /// </summary>
    public static void Store(IEnumerable<SyncLocation> locations, OneDriveConfig config)
    {
        var all = locations.ToList();
        config.Overrides = [.. all.Where(l => l.IsDetected).Select(OverrideOf).OfType<SyncFolderOverride>()];
        config.Custom    = [.. all.Where(l => !l.IsDetected).Select(l => new SyncFolderEntry(l.Id, l.Label.Trim(), l.FolderPath, Hidden: !l.Shown))];
    }

    /// <summary>A new location for <paramref name="folder"/>, which the user picked: shown, and named after the folder.</summary>
    public static SyncLocation Added(string folder)
    {
        var name = NameOf(folder);
        return new SyncLocation(AddedIdPrefix + Guid.NewGuid().ToString("N")[..8], folder, name, IsDetected: false, name, Shown: true);
    }

    /// <summary>Whether two paths name the same folder, whatever their case or trailing separator.</summary>
    public static bool SameFolder(string a, string b)
        => string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);



    private static SyncFolderOverride? OverrideOf(SyncLocation location)
    {
        var renamed = !string.IsNullOrWhiteSpace(location.Label)
                   && !string.Equals(location.Label.Trim(), location.DefaultLabel, StringComparison.Ordinal);
        if (!renamed && location.Shown) return null;
        return new SyncFolderOverride(location.Id, renamed ? location.Label.Trim() : null, Hidden: !location.Shown);
    }

    /// <summary>A folder's own name, or the whole path for a drive's root, which has none.</summary>
    private static string NameOf(string folder)
    {
        var name = Path.GetFileName(folder.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? folder : name;
    }
}
