using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.IO.Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace Nexaflow.Features.WindowsFileSystem.Services;

/// <summary>
/// Owns the experience→criteria mappings, the HKCR background scan, and the fast
/// reverse index used to resolve which experiences apply to a given file.
/// Accessed by both <see cref="FileActionManager"/> (for filtering) and the
/// File Type Actions Options control (for editing).
/// </summary>
public sealed class FileMapManager
{
    // ── Singleton ────────────────────────────────────────────────────────────

    public static FileMapManager Instance { get; } = new();

    /// <summary>The experience every file matches: the commands that apply to any file (copy, rename, zip, properties), never a way to open one.</summary>
    public const string EveryFileExperience = "/";

    /// <summary>Why the file map's own persistence may use the disk directly: it is this machine's config, never a file
    /// a person opened.</summary>
    private const string OwnStore = "the file map's mappings, manifest and index under the app's config folder";
    private FileMapManager() { }

    // ── Persistence paths ────────────────────────────────────────────────────

    // Set in Initialize from the app config base dir (ConfigManager.BaseDir) so the file map
    // lives under the active config root — identical to the old %AppData%\Smile\nexaflow\filemap
    // for a normal run, but correctly isolated for a NEXAFLOW_CONFIG_DIR run (e.g. UI tests).
    private string _filemapDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Smile", "nexaflow", "filemap");

    private string IndexPath           => Path.Combine(_filemapDir, "_index.bin");
    private string DefaultsManifestPath => Path.Combine(_filemapDir, "_defaults.json");

    // ── In-memory state ──────────────────────────────────────────────────────

    private readonly Dictionary<string, ExperienceMapping> _mappings = new(StringComparer.OrdinalIgnoreCase);
    private volatile ReverseIndex _index = new();

    private static readonly JsonSerializerOptions _jsonOpts = new()
    {
        WriteIndented            = true,
        PropertyNameCaseInsensitive = true,
        Converters               = { new JsonStringEnumConverter() },
    };

    // ── Public API ───────────────────────────────────────────────────────────

    [LocalDiskOnly(OwnStore)]
    public void Initialize(string baseDir)
    {
        _filemapDir = Path.Combine(baseDir, "filemap");

        Directory.CreateDirectory(_filemapDir);

        // Drop leftover /registry/.ext entries from the retired HKCR scan (some may have been promoted to
        // User-source by the old "disable registry mapping" path and would otherwise pollute the tree).
        bool cleaned = CleanupLegacyRegistryMappings();

        // Seed / merge bundled default mappings, preserving user customizations.
        bool defaultsChanged = SyncBundledDefaults();

        // Load all per-mapping JSON files
        LoadMappings();

        // Fast startup: reuse the pre-built index unless the defaults just changed / cleanup ran.
        if (defaultsChanged || cleaned || !TryLoadIndex())
            RebuildIndex();
    }

    /// <summary>
    /// Deletes any <c>registry_*.json</c> mapping files left over from the retired HKCR scan. Returns
    /// true when at least one was removed (so the caller rebuilds the index). The <c>/registry/.ext</c>
    /// namespace was synthetic and matched no action; these files only ever cluttered the Options tree.
    /// </summary>
    [LocalDiskOnly(OwnStore)]
    private bool CleanupLegacyRegistryMappings()
    {
        bool removed = false;
        try
        {
            foreach (var file in Directory.GetFiles(_filemapDir, "registry_*.json"))
            {
                try { File.Delete(file); removed = true; } catch { }
            }
        }
        catch { }
        return removed;
    }

    /// <summary>
    /// Ensures every registered action's ExperienceId has at least an empty
    /// mapping entry so it appears in the Options tree.
    /// </summary>
    public void RegisterKnownExperiences(IEnumerable<string> experienceIds)
    {
        bool dirty = false;
        foreach (var id in experienceIds)
        {
            if (string.IsNullOrEmpty(id)) continue;
            if (!_mappings.ContainsKey(id))
            {
                _mappings[id] = new ExperienceMapping { ExperienceId = id, Source = MappingSource.User };
                dirty = true;
            }
        }
        if (dirty) RebuildIndex();
    }

    /// <summary>
    /// Returns all User-source experience IDs for the Options tree view.
    /// Registry-source entries (auto-generated from HKCR scan) are excluded —
    /// they are index implementation details, not user-editable categories.
    /// </summary>
    public IReadOnlyList<string> GetAllExperienceIds()
    {
        lock (_mappings)
            return [.. _mappings.Values
                .Where(m => m.Source == MappingSource.User)
                .Select(m => m.ExperienceId)
                .OrderBy(k => k, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>
    /// Returns the <see cref="ExperienceMapping"/> for a given ID, or null.
    /// </summary>
    public ExperienceMapping? GetMapping(string experienceId)
    {
        lock (_mappings)
            return _mappings.TryGetValue(experienceId, out var m) ? m : null;
    }

    /// <summary>
    /// Saves (or creates) a mapping and triggers an index rebuild.
    /// </summary>
    public void SaveMapping(ExperienceMapping mapping)
    {
        lock (_mappings)
            _mappings[mapping.ExperienceId] = mapping;

        WriteMapping(mapping);
        RebuildIndex();
    }

    /// <summary>
    /// Deletes a mapping file and removes it from the in-memory state.
    /// </summary>
    [LocalDiskOnly(OwnStore)]
    public void DeleteMapping(string experienceId)
    {
        lock (_mappings)
            _mappings.Remove(experienceId);

        string path = MappingFilePath(experienceId);
        if (File.Exists(path)) File.Delete(path);
        RebuildIndex();
    }

    /// <summary>
    /// The bundled default mapping for <paramref name="experienceId"/>, or null when the id has no
    /// bundled default (a user-created experience). Backs the File Type Actions "Reset to Default" button.
    /// </summary>
    public ExperienceMapping? GetBundledDefault(string experienceId) =>
        BundledDefaults().FirstOrDefault(m =>
            string.Equals(m.ExperienceId, experienceId, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Restores <paramref name="experienceId"/> to its bundled default criteria — discarding any user
    /// customization — and re-marks it unmodified in the defaults manifest so a future bundled-default
    /// change auto-refreshes it again. No-op (returns null) when the id has no bundled default.
    /// </summary>
    public ExperienceMapping? ResetToDefault(string experienceId)
    {
        var def = GetBundledDefault(experienceId);
        if (def is null) return null;

        var reset = CloneMapping(def);
        SaveMapping(reset);   // writes the mapping file + rebuilds the index

        // Re-baseline: an experience the user has explicitly restored to default should track future
        // default changes, exactly as an untouched one does.
        var manifest = LoadDefaultsManifest();
        if (manifest is not null)
        {
            manifest.Mappings[experienceId] = HashMapping(reset);
            SaveDefaultsManifest(manifest);
        }
        return reset;
    }

    private static ExperienceMapping CloneMapping(ExperienceMapping m) => new()
    {
        ExperienceId = m.ExperienceId,
        Source       = m.Source,
        Criteria     = [.. m.Criteria.Select(c => new FileSelectionCriteria { Type = c.Type, Value = c.Value })],
    };

    /// <summary>Candidate extensions for a file name, longest (most-specific) first:
    /// <c>foo.tar.gz</c> → <c>.tar.gz</c>, <c>.gz</c>. Lets compound extensions match.</summary>
    private static IEnumerable<string> ExtensionCandidates(string fileName)
    {
        var name = Path.GetFileName(fileName).ToLowerInvariant();
        for (int i = name.IndexOf('.'); i >= 0; i = name.IndexOf('.', i + 1))
            yield return name[i..];
    }

    /// <summary>
    /// Returns all experience IDs that apply to the given file, including
    /// all ancestor IDs (hierarchical propagation).
    /// </summary>
    /// <param name="includeOptional">
    /// When true (the default — action strip, Default-Actions candidates) experiences claimed only via
    /// <see cref="CriteriaType.OptionalExtension"/> are included. Pass false for the right-click menu so a
    /// secondary capability (e.g. inspecting a <c>*.docx</c> as an archive) doesn't clutter it.
    /// </param>
    public IReadOnlyList<string> GetExperiencesForFile(FileSubject file, bool includeOptional = true)
    {
        var idx = _index;
        var ext = Path.GetExtension(file.Path).ToLowerInvariant();

        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 1. Extension lookup — try compound extensions (.tar.gz) as well as the bare one (.gz).
        foreach (var cand in ExtensionCandidates(file.Name))
        {
            if (idx.ByExtension.TryGetValue(cand, out var byExt))
                foreach (var id in byExt) matched.Add(id);
            if (includeOptional && idx.ByOptionalExtension.TryGetValue(cand, out var byOpt))
                foreach (var id in byOpt) matched.Add(id);
        }
        if (idx.ByExtension.TryGetValue("*", out var universal))
            foreach (var id in universal) matched.Add(id);
        if (includeOptional && idx.ByOptionalExtension.TryGetValue("*", out var universalOpt))
            foreach (var id in universalOpt) matched.Add(id);

        // 2. PerceivedType
        if (!string.IsNullOrEmpty(ext))
        {
            var info = ShellTypeResolver.Resolve(ext);
            if (info is not null)
            {
                if (!string.IsNullOrEmpty(info.PerceivedType) &&
                    idx.ByPerceivedType.TryGetValue(info.PerceivedType.ToLowerInvariant(), out var byPt))
                    foreach (var id in byPt) matched.Add(id);

                // 3. ContentType
                if (!string.IsNullOrEmpty(info.ContentType))
                    foreach (var (pattern, id) in idx.ContentTypeRules)
                        if (ContentTypeMatches(pattern, info.ContentType))
                            matched.Add(id);
            }
        }

        // 4. MagicNumber (lazy — only when worth checking)
        if (idx.MagicExtensions.Contains(ext) && file.LocalFile is { } local)
        {
            try
            {
                var typeName = DetectMagicType(local);
                if (typeName is not null &&
                    idx.ByMagicNumber.TryGetValue(typeName, out var byMagic))
                    foreach (var id in byMagic) matched.Add(id);
            }
            catch { }
        }

        // 5. PathPattern
        foreach (var (pattern, id) in idx.PathPatternRules)
            if (GlobMatch(file.Path, pattern))
                matched.Add(id);

        // 6. Hierarchical expansion: /binary/installer → also /binary, /
        var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var id in matched)
        {
            expanded.Add(id);
            var parts = id.TrimStart('/').Split('/');
            for (int i = 1; i < parts.Length; i++)
                expanded.Add("/" + string.Join("/", parts[..i]));
            expanded.Add("/");
        }

        return [.. expanded];
    }

    // ── Persistence helpers ───────────────────────────────────────────────────

    /// <summary>
    /// Tracks the pristine default content per experience so an app update can refresh the bundled
    /// defaults a user hasn't customized without clobbering the ones they have. <see cref="BundleHash"/>
    /// is the hash of the whole bundle so an unchanged bundle is a fast no-op; <see cref="Mappings"/>
    /// records, per experience id, the hash of the default we last wrote — an on-disk file still equal
    /// to it is "unmodified" and safe to update.
    /// </summary>
    private sealed class DefaultsManifest
    {
        public string BundleHash { get; set; } = string.Empty;
        public Dictionary<string, string> Mappings { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Seeds the bundled default mappings on first run and, on later runs, merges changed defaults:
    /// brand-new defaults are added, defaults the user hasn't touched are refreshed, and
    /// user-customized mappings are preserved. Returns true when any mapping file was written/deleted
    /// (so the caller rebuilds the index).
    ///
    /// First-merge note: the very first release shipping this should NOT change default-filemap.json,
    /// so the baseline is captured from today's pristine files — without a recorded baseline an
    /// old-pristine default is indistinguishable from a user edit and is conservatively preserved.
    /// </summary>
    [LocalDiskOnly(OwnStore)]
    private bool SyncBundledDefaults()
    {
        if (!File.Exists(BundledDefaultMapPath)) return false;

        string bundleText = File.ReadAllText(BundledDefaultMapPath);
        var defaults = JsonSerializer.Deserialize<List<ExperienceMapping>>(bundleText, _jsonOpts);
        if (defaults is null) return false;

        _bundledDefaults = defaults;   // warm the cache used by GetBundledDefault / ResetToDefault
        return ApplyBundledDefaults(defaults, Hash(bundleText));
    }

    /// <summary>Path to the read-only bundled mapping seed shipped with the app.</summary>
    private static string BundledDefaultMapPath =>
        Path.Combine(AppContext.BaseDirectory, "FileActions", "default-filemap.json");

    private List<ExperienceMapping>? _bundledDefaults;

    /// <summary>The bundled default mappings (from <c>default-filemap.json</c>), loaded once. Empty when
    /// the seed is missing.</summary>
    [LocalDiskOnly(OwnStore)]
    private IReadOnlyList<ExperienceMapping> BundledDefaults()
    {
        if (_bundledDefaults is not null) return _bundledDefaults;
        try
        {
            if (File.Exists(BundledDefaultMapPath))
                _bundledDefaults = JsonSerializer.Deserialize<List<ExperienceMapping>>(
                    File.ReadAllText(BundledDefaultMapPath), _jsonOpts);
        }
        catch { }
        return _bundledDefaults ??= [];
    }

    /// <summary>
    /// Core of <see cref="SyncBundledDefaults"/>, split out for testing: merges <paramref name="defaults"/>
    /// (already deserialized) keyed by <paramref name="bundleHash"/> against the on-disk mappings and the
    /// hash manifest. Returns true when any mapping file was written/deleted.
    /// </summary>
    [LocalDiskOnly(OwnStore)]
    internal bool ApplyBundledDefaults(List<ExperienceMapping> defaults, string bundleHash)
    {
        var manifest = LoadDefaultsManifest();
        if (manifest is not null && manifest.BundleHash == bundleHash)
            return false;   // bundle unchanged since last sync — nothing to do

        manifest ??= new DefaultsManifest();
        bool changed = false;

        var bundledIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in defaults)
        {
            if (string.IsNullOrEmpty(d.ExperienceId)) continue;
            bundledIds.Add(d.ExperienceId);

            string defaultHash = HashMapping(d);
            string path        = MappingFilePath(d.ExperienceId);

            if (!File.Exists(path))
            {
                // A default the user doesn't have yet — add it.
                WriteMapping(d);
                manifest.Mappings[d.ExperienceId] = defaultHash;
                changed = true;
                continue;
            }

            string onDiskHash = HashOnDisk(path);
            string baseline   = manifest.Mappings.TryGetValue(d.ExperienceId, out var b) ? b : defaultHash;
            if (onDiskHash == baseline)
            {
                // Unmodified (still equals the default we last wrote / the current default) — refresh.
                if (onDiskHash != defaultHash) { WriteMapping(d); changed = true; }
                manifest.Mappings[d.ExperienceId] = defaultHash;
            }
            else if (!manifest.Mappings.ContainsKey(d.ExperienceId))
            {
                // First sync after upgrade with no recorded baseline: assume the existing file is the
                // user's and record it, so future bundle changes never clobber it.
                manifest.Mappings[d.ExperienceId] = onDiskHash;
            }
            // else: recorded baseline exists and the file diverged → user-customized → preserve.
        }

        // A default removed from the bundle and still pristine on disk → clean it up.
        foreach (var (id, recordedHash) in manifest.Mappings.ToList())
        {
            if (bundledIds.Contains(id)) continue;
            string path = MappingFilePath(id);
            if (File.Exists(path) && HashOnDisk(path) == recordedHash)
            {
                File.Delete(path);
                changed = true;
            }
            manifest.Mappings.Remove(id);
        }

        manifest.BundleHash = bundleHash;
        SaveDefaultsManifest(manifest);
        return changed;
    }

    [LocalDiskOnly(OwnStore)]
    private DefaultsManifest? LoadDefaultsManifest()
    {
        try
        {
            return File.Exists(DefaultsManifestPath)
                ? JsonSerializer.Deserialize<DefaultsManifest>(File.ReadAllText(DefaultsManifestPath), _jsonOpts)
                : null;
        }
        catch { return null; }
    }

    [LocalDiskOnly(OwnStore)]
    private void SaveDefaultsManifest(DefaultsManifest manifest)
    {
        try { File.WriteAllText(DefaultsManifestPath, JsonSerializer.Serialize(manifest, _jsonOpts)); }
        catch { }
    }

    /// <summary>Canonical content hash of a mapping (serialized through <see cref="_jsonOpts"/>).</summary>
    private string HashMapping(ExperienceMapping mapping) =>
        Hash(JsonSerializer.Serialize(mapping, _jsonOpts));

    /// <summary>Canonical content hash of an on-disk mapping file (whitespace/order insensitive).</summary>
    [LocalDiskOnly(OwnStore)]
    private string HashOnDisk(string path)
    {
        try
        {
            string text = File.ReadAllText(path);
            var m = JsonSerializer.Deserialize<ExperienceMapping>(text, _jsonOpts);
            return m is not null ? HashMapping(m) : Hash(text);
        }
        catch { return string.Empty; }
    }

    private static string Hash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [LocalDiskOnly(OwnStore)]
    private void LoadMappings()
    {
        lock (_mappings)
        {
            _mappings.Clear();
            foreach (var file in Directory.GetFiles(_filemapDir, "*.json"))
            {
                if (Path.GetFileName(file).StartsWith('_')) continue;
                try
                {
                    var m = JsonSerializer.Deserialize<ExperienceMapping>(
                        File.ReadAllText(file), _jsonOpts);
                    if (m is not null && !string.IsNullOrEmpty(m.ExperienceId))
                        _mappings[m.ExperienceId] = m;
                }
                catch { }
            }
        }
    }

    [LocalDiskOnly(OwnStore)]
    private void WriteMapping(ExperienceMapping mapping)
    {
        string path = MappingFilePath(mapping.ExperienceId);
        File.WriteAllText(path, JsonSerializer.Serialize(mapping, _jsonOpts));
    }

    private string MappingFilePath(string experienceId)
    {
        string safe = experienceId.TrimStart('/').Replace('/', '_');
        if (string.IsNullOrEmpty(safe)) safe = "root";
        return Path.Combine(_filemapDir, safe + ".json");
    }

    // ── Index ─────────────────────────────────────────────────────────────────

    private sealed class ReverseIndex
    {
        public Dictionary<string, List<string>> ByExtension      { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Extension → experiences claimed via <see cref="CriteriaType.OptionalExtension"/> — action-strip
        /// availability only; deliberately excluded from <see cref="GetMatchSpecificity"/> and the right-click menu.</summary>
        public Dictionary<string, List<string>> ByOptionalExtension { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<string>> ByPerceivedType  { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public List<(string Pattern, string Id)> ContentTypeRules { get; init; } = [];
        public List<(string Pattern, string Id)> PathPatternRules { get; init; } = [];
        public HashSet<string>                   MagicExtensions  { get; init; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<string>> ByMagicNumber    { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private void RebuildIndex()
    {
        var idx = new ReverseIndex();

        IReadOnlyList<ExperienceMapping> snapshot;
        lock (_mappings) snapshot = [.. _mappings.Values];

        foreach (var mapping in snapshot)
        {
            var id = mapping.ExperienceId;
            foreach (var c in mapping.Criteria)
            {
                switch (c.Type)
                {
                    case CriteriaType.Extension:
                        AddToDict(idx.ByExtension, ExtensionKey(c.Value), id);
                        break;
                    case CriteriaType.OptionalExtension:
                        AddToDict(idx.ByOptionalExtension, ExtensionKey(c.Value), id);
                        break;
                    case CriteriaType.PerceivedType:
                        AddToDict(idx.ByPerceivedType, c.Value.ToLowerInvariant(), id);
                        break;
                    case CriteriaType.ContentType:
                        idx.ContentTypeRules.Add((c.Value, id));
                        break;
                    case CriteriaType.MagicNumber:
                        AddToDict(idx.ByMagicNumber, c.Value, id);
                        // Track which extensions need magic-number checking
                        // (populated further during HKCR scan; for now flag all)
                        break;
                    case CriteriaType.PathPattern:
                        idx.PathPatternRules.Add((c.Value, id));
                        break;
                }
            }
        }

        Interlocked.Exchange(ref _index, idx);
        WriteIndex(idx);
    }

    private static void AddToDict(Dictionary<string, List<string>> dict, string key, string value)
    {
        if (!dict.TryGetValue(key, out var list)) { list = []; dict[key] = list; }
        list.Add(value);
    }

    /// <summary>Reverse-index key for an extension criterion: <c>*.*</c> → <c>*</c>, <c>*.gz</c> → <c>.gz</c>,
    /// bare <c>.gz</c> → <c>.gz</c>. Shared by the Extension and OptionalExtension index passes.</summary>
    private static string ExtensionKey(string value) =>
        value == "*.*"         ? "*"
      : value.StartsWith("*.") ? value[1..].ToLowerInvariant()
      :                          value.ToLowerInvariant();

    // ── Index serialisation ───────────────────────────────────────────────────

    private sealed class IndexDto
    {
        public Dictionary<string, List<string>>     ByExtension        { get; set; } = [];
        public Dictionary<string, List<string>>     ByOptionalExtension { get; set; } = [];
        public Dictionary<string, List<string>>     ByPerceivedType  { get; set; } = [];
        public List<string[]>                        ContentTypeRules { get; set; } = [];
        public List<string[]>                        PathPatternRules { get; set; } = [];
        public List<string>                          MagicExtensions  { get; set; } = [];
        public Dictionary<string, List<string>>     ByMagicNumber    { get; set; } = [];
    }

    [LocalDiskOnly(OwnStore)]
    private void WriteIndex(ReverseIndex idx)
    {
        try
        {
            var dto = new IndexDto
            {
                ByExtension         = new(idx.ByExtension,         StringComparer.OrdinalIgnoreCase),
                ByOptionalExtension = new(idx.ByOptionalExtension, StringComparer.OrdinalIgnoreCase),
                ByPerceivedType = new(idx.ByPerceivedType, StringComparer.OrdinalIgnoreCase),
                ContentTypeRules = [.. idx.ContentTypeRules.Select(r => new[] { r.Pattern, r.Id })],
                PathPatternRules = [.. idx.PathPatternRules.Select(r => new[] { r.Pattern, r.Id })],
                MagicExtensions  = [.. idx.MagicExtensions],
                ByMagicNumber    = new(idx.ByMagicNumber, StringComparer.OrdinalIgnoreCase),
            };
            File.WriteAllText(IndexPath, JsonSerializer.Serialize(dto, _jsonOpts));
        }
        catch { }
    }

    [LocalDiskOnly(OwnStore)]
    private bool TryLoadIndex()
    {
        try
        {
            if (!File.Exists(IndexPath)) return false;
            var dto = JsonSerializer.Deserialize<IndexDto>(File.ReadAllText(IndexPath), _jsonOpts);
            if (dto is null) return false;

            var idx = new ReverseIndex
            {
                ByExtension         = new(dto.ByExtension,         StringComparer.OrdinalIgnoreCase),
                ByOptionalExtension = new(dto.ByOptionalExtension, StringComparer.OrdinalIgnoreCase),
                ByPerceivedType  = new(dto.ByPerceivedType, StringComparer.OrdinalIgnoreCase),
                ContentTypeRules = [.. dto.ContentTypeRules.Select(r => (r[0], r[1]))],
                PathPatternRules = [.. dto.PathPatternRules.Select(r => (r[0], r[1]))],
                MagicExtensions  = new(dto.MagicExtensions, StringComparer.OrdinalIgnoreCase),
                ByMagicNumber    = new(dto.ByMagicNumber, StringComparer.OrdinalIgnoreCase),
            };
            Interlocked.Exchange(ref _index, idx);
            return true;
        }
        catch { return false; }
    }

    // ── Default-action specificity ────────────────────────────────────────────

    /// <summary>
    /// Returns the highest-specificity match level for <paramref name="experienceId"/>
    /// against <paramref name="file"/>:
    /// 5 = PathPattern-specific, 4 = Extension-specific, 3 = MagicNumber,
    /// 2 = PerceivedType, 1 = ContentType, 0 = Universal (*.*), -1 = not matched.
    /// A PathPattern scope (an explicit file/folder/glob target) is the most specific
    /// user intent, so it outranks an extension match and wins the default-open decision.
    /// An experience ID is considered matched at level N when it is equal to, or an
    /// ancestor of, any ID directly indexed at that level for this file.
    /// The "/" root ID is always Universal (0) — never elevated by more specific criteria.
    /// </summary>
    public int GetMatchSpecificity(FileSubject file, string experienceId)
    {
        if (string.IsNullOrEmpty(experienceId)) return -1;

        // "/" is always Universal; don't let it inherit a higher specificity.
        bool isRootId = experienceId == "/";

        var idx = _index;
        var ext = Path.GetExtension(file.Path).ToLowerInvariant();

        if (!isRootId)
        {
            // PathPattern-specific (level 5) — an explicit path/glob scope beats everything.
            foreach (var (pattern, id) in idx.PathPatternRules)
                if (GlobMatch(file.Path, pattern) && IsAncestorOrSelf([id], experienceId)) return 5;

            // Extension-specific (level 4) — compound extensions (.tar.gz) count, longest first.
            foreach (var cand in ExtensionCandidates(file.Name))
                if (idx.ByExtension.TryGetValue(cand, out var byExt) &&
                    IsAncestorOrSelf(byExt, experienceId)) return 4;

            // MagicNumber (level 3)
            if (idx.MagicExtensions.Contains(ext) && file.LocalFile is { } local)
            {
                try
                {
                    var typeName = DetectMagicType(local);
                    if (typeName is not null &&
                        idx.ByMagicNumber.TryGetValue(typeName, out var byMagic) &&
                        IsAncestorOrSelf(byMagic, experienceId)) return 3;
                }
                catch { }
            }

            // PerceivedType (level 2)
            if (!string.IsNullOrEmpty(ext))
            {
                var info = ShellTypeResolver.Resolve(ext);
                if (info is not null)
                {
                    if (!string.IsNullOrEmpty(info.PerceivedType) &&
                        idx.ByPerceivedType.TryGetValue(info.PerceivedType.ToLowerInvariant(), out var byPt) &&
                        IsAncestorOrSelf(byPt, experienceId)) return 2;

                    // ContentType (level 1)
                    if (!string.IsNullOrEmpty(info.ContentType))
                        foreach (var (pattern, id) in idx.ContentTypeRules)
                            if (ContentTypeMatches(pattern, info.ContentType) &&
                                IsAncestorOrSelf([id], experienceId)) return 1;
                }
            }
        }

        // Universal "*" (level 0)
        if (idx.ByExtension.TryGetValue("*", out var universal) &&
            IsAncestorOrSelf(universal, experienceId)) return 0;

        // "/" is always in the expanded set for any matched file
        if (isRootId) return 0;

        return -1;
    }

    /// <summary>
    /// Returns true when <paramref name="targetId"/> is equal to or an ancestor of
    /// any ID in <paramref name="directlyMatched"/> (i.e. targetId is a prefix of that ID).
    /// </summary>
    private static bool IsAncestorOrSelf(IEnumerable<string> directlyMatched, string targetId)
    {
        string prefix = targetId.TrimEnd('/') + "/";
        foreach (var id in directlyMatched)
        {
            if (id.Equals(targetId, StringComparison.OrdinalIgnoreCase)) return true;
            if (id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    // ── Matching helpers ──────────────────────────────────────────────────────

    /// <summary>
    /// Reads the first 12 bytes of a file and returns a well-known type name
    /// (e.g. "PDF", "ZIP", "PNG") or null if unrecognised.
    /// The names match what users enter as <see cref="CriteriaType.MagicNumber"/> values. Reads only a file the
    /// file system resolved to this disk (<see cref="FileSubject.LocalFile"/>), and nothing when it is not there.
    /// </summary>
    [LocalDiskOnly("a file the file system resolved to this disk; one on a location is matched by name")]
    private static string? DetectMagicType(string localFile)
    {
        if (!File.Exists(localFile)) return null;

        // 132 bytes so the DICOM marker at offset 128 (after the 128-byte preamble) is covered too.
        Span<byte> buf = stackalloc byte[132];
        int read;
        using (var fs = File.OpenRead(localFile))
            read = fs.Read(buf);
        if (read < 2) return null;

        // PDF: %PDF
        if (read >= 4 && buf[0] == 0x25 && buf[1] == 0x50 && buf[2] == 0x44 && buf[3] == 0x46)
            return "PDF";
        // PNG: \x89PNG
        if (read >= 4 && buf[0] == 0x89 && buf[1] == 0x50 && buf[2] == 0x4E && buf[3] == 0x47)
            return "PNG";
        // JPEG: \xFF\xD8\xFF
        if (read >= 3 && buf[0] == 0xFF && buf[1] == 0xD8 && buf[2] == 0xFF)
            return "JPEG";
        // GIF87a / GIF89a
        if (read >= 6 && buf[0] == 0x47 && buf[1] == 0x49 && buf[2] == 0x46 && buf[3] == 0x38)
            return "GIF";
        // ZIP: PK\x03\x04
        if (read >= 4 && buf[0] == 0x50 && buf[1] == 0x4B && buf[2] == 0x03 && buf[3] == 0x04)
            return "ZIP";
        // 7-Zip: 7z\xBC\xAF
        if (read >= 4 && buf[0] == 0x37 && buf[1] == 0x7A && buf[2] == 0xBC && buf[3] == 0xAF)
            return "7ZIP";
        // RAR: Rar!\x1A\x07
        if (read >= 6 && buf[0] == 0x52 && buf[1] == 0x61 && buf[2] == 0x72 && buf[3] == 0x21 && buf[4] == 0x1A && buf[5] == 0x07)
            return "RAR";
        // BMP: BM
        if (read >= 2 && buf[0] == 0x42 && buf[1] == 0x4D)
            return "BMP";
        // WEBP: RIFF....WEBP (bytes 0-3 = RIFF, bytes 8-11 = WEBP)
        if (read >= 12 &&
            buf[0] == 0x52 && buf[1] == 0x49 && buf[2] == 0x46 && buf[3] == 0x46 &&
            buf[8] == 0x57 && buf[9] == 0x45 && buf[10] == 0x42 && buf[11] == 0x50)
            return "WEBP";
        // DICOM Part-10: "DICM" at offset 128 (after the 128-byte preamble). Catches extensionless CD
        // instances (IM_0001) that carry no .dcm extension.
        if (read >= 132 && buf[128] == 0x44 && buf[129] == 0x49 && buf[130] == 0x43 && buf[131] == 0x4D)
            return "DICOM";

        return null;
    }

    private static bool ContentTypeMatches(string pattern, string value)
    {
        if (pattern is "*" or "") return true;
        if (pattern.EndsWith("/*"))
        {
            var prefix = pattern[..^2];
            return value.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
        }
        return string.Equals(pattern, value, StringComparison.OrdinalIgnoreCase);
    }

    private static bool GlobMatch(string path, string pattern)
    {
        if (pattern is "*" or "*.*") return true;
        return Glob.IsMatch(path, pattern);
    }
}
