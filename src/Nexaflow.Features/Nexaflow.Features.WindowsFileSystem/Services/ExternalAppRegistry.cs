using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.FilePane;
using Nexaflow.Icons;
using Nexaflow.IO.Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Nexaflow.Features.WindowsFileSystem.Services;

/// <summary>
/// Singleton that owns the live <see cref="ExternalAppsConfig"/> snapshot and
/// produces <see cref="CustomAction"/> instances matching a selected set of files.
/// Updated by <c>ExternalAppsEditorControl</c> on Save.
/// </summary>
public sealed class ExternalAppRegistry
{
    public static ExternalAppRegistry Instance { get; } = new();
    private ExternalAppRegistry() { }

    private ExternalAppsConfig _config = new();

    public void Initialize(ExternalAppsConfig config) => _config = config;

    /// <summary>Replaces the held config and any cached projections.</summary>
    public void Update(ExternalAppsConfig config) => _config = config;

    public bool UseRegistryMapping => _config.UseRegistryMapping;

    /// <summary>Looks up a held app by its stable <see cref="ExternalAppDefinition.Id"/>, or null.</summary>
    public ExternalAppDefinition? FindById(string id) =>
        string.IsNullOrEmpty(id) ? null : _config.Apps.FirstOrDefault(a => a.Id == id);

    /// <summary>
    /// Assigns a stable <see cref="ExternalAppDefinition.Id"/> to any held app missing one. Returns true
    /// when at least one was assigned so the caller persists the config — Default Action overrides
    /// reference apps by id, so the ids must survive restarts. Idempotent.
    /// </summary>
    public bool BackfillIds()
    {
        bool changed = false;
        foreach (var app in _config.Apps)
            if (string.IsNullOrEmpty(app.Id)) { app.Id = Guid.NewGuid().ToString("N"); changed = true; }
        return changed;
    }

    /// <summary>
    /// Returns a fresh <see cref="CustomAction"/> for each of <see cref="MatchingApps"/>, handing its program the files
    /// as <paramref name="files"/> says Windows finds them.
    /// Safe to call from a background thread; each action's icon is named (<see cref="ResolveIcon"/>), never loaded.
    /// </summary>
    public IReadOnlyList<CustomAction> Resolve(IReadOnlyList<FilePaneItem> selected, IVirtualFileSystem files)
        => [.. MatchingApps(selected).Select(def => new CustomAction(def, files, ResolveIcon(def)))];

    /// <summary>
    /// The definitions whose extension matches every file in <paramref name="selected"/> and whose multi-file mode
    /// permits the current selection size.
    /// </summary>
    public IReadOnlyList<ExternalAppDefinition> MatchingApps(IReadOnlyList<FilePaneItem> selected)
    {
        var apps = _config.Apps;
        if (apps == null || apps.Count == 0 || selected.Count == 0) return Array.Empty<ExternalAppDefinition>();

        // Multi-file selection requires multi-file capable definitions.
        bool multi = selected.Count > 1;

        // All selected entries must be files (CustomAction targets files, not folders/drives).
        if (selected.Any(e => e.IsFolder || e.Place is not null)) return Array.Empty<ExternalAppDefinition>();

        var exts = selected
            .Select(e => Path.GetExtension(e.Name).TrimStart('.').ToLowerInvariant())
            .ToList();

        var results = new List<ExternalAppDefinition>(apps.Count);
        foreach (var def in apps)
        {
            if (multi && def.MultiFile == MultiFileMode.SingleFileOnly) continue;

            bool matches = def.Criteria is { Count: > 0 }
                ? MatchesCriteria(def.Criteria, selected)
                : MatchesAll(def.Extension, exts);
            if (!matches) continue;

            results.Add(def);
        }
        return results;
    }

    /// <summary>
    /// The picture <paramref name="def"/>'s button wears: its own icon when it names one, else its program's first icon.
    /// Named, not loaded — the view draws it, and keeps the button's glyph when the file holds no such icon.
    /// </summary>
    internal static ShellIconRef? ResolveIcon(ExternalAppDefinition def)
        => ShellIconRef.Parse(def.IconPath) ?? ShellIconRef.Parse(def.ApplicationPath);

    private static bool MatchesAll(string defExt, IReadOnlyList<string> selectedExts)
    {
        if (string.IsNullOrEmpty(defExt) || defExt == "*" || defExt == "*.*") return true;
        // Accept "*.tft", ".tft", or "tft" — normalize to bare extension.
        var want = defExt.StartsWith("*.") ? defExt[2..].ToLowerInvariant()
                 : defExt.TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(want) || want == "*") return true;
        foreach (var e in selectedExts)
            if (!string.Equals(e, want, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }

    /// <summary>
    /// True when every selected file satisfies at least one criterion. Only
    /// <see cref="CriteriaType.Extension"/> and <see cref="CriteriaType.PathPattern"/>
    /// are honored — the wizard never emits the others for an external app.
    /// </summary>
    private static bool MatchesCriteria(IReadOnlyList<FileSelectionCriteria> criteria, IReadOnlyList<FilePaneItem> selected)
    {
        foreach (var entry in selected)
        {
            bool any = false;
            foreach (var c in criteria)
                if (CriterionMatches(c, entry)) { any = true; break; }
            if (!any) return false;
        }
        return true;
    }

    private static bool CriterionMatches(FileSelectionCriteria c, FilePaneItem entry) => c.Type switch
    {
        CriteriaType.Extension   => ExtensionMatches(c.Value,
                                        Path.GetExtension(entry.Name).TrimStart('.').ToLowerInvariant()),
        CriteriaType.PathPattern => c.Value is "*" or "*.*" || Glob.IsMatch(entry.Path, c.Value),
        _                        => false,
    };

    private static bool ExtensionMatches(string value, string ext)
    {
        if (string.IsNullOrEmpty(value) || value == "*" || value == "*.*") return true;
        var want = value.StartsWith("*.") ? value[2..].ToLowerInvariant()
                 : value.TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(want) || want == "*") return true;
        return string.Equals(ext, want, StringComparison.OrdinalIgnoreCase);
    }
}
