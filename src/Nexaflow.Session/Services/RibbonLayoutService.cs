using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Nexaflow.Icons;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Shell;

namespace Nexaflow.Session.Services;

///<summary>
/// Persists and restores the ribbon layout for a single Workspace to/from
/// <c>{workspaceDir}\ribbon.json</c>. One instance is shared by every WorkspaceRuntime on the workspace.
///
/// This class is intentionally a pure data layer — it only handles serialisation of
/// <see cref="RibbonEntry"/> records (label, icon, look, kind, page-kind, page-params), which a window draws. Persisted items
/// carry no runtime open-behaviour: a button opens via its <c>PageKind</c>/<c>PageParams</c> routed
/// through the owning window's command, so loaded items need no per-window delegate fix-up.
/// <para>
/// The file is <c>{ "Version": 2, "Items": [...] }</c>. Version 1 was the bare item array, with the icon an emoji
/// and the one colour an <c>AccentColor</c> hex applied to the icon and label; it reads as the same items with
/// that colour as their <c>Foreground</c>, and is written back as version 2 on the next save. The icon and colour
/// strings need no mapping: <see cref="IconRef"/> reads a bare string as an emoji, and a colour's saved text is a hex
/// either way.
/// </para>
/// </summary>
public sealed class RibbonLayoutService
{
    public const int CurrentVersion = 2;

    private readonly string _path;

    private static readonly JsonSerializerOptions _opts = new()
    {
        WriteIndented          = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault,
        // A user's own file: keep emoji and accented labels readable rather than \u-escaped.
        Encoder                = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters             = { new JsonStringEnumConverter() },
        // The file's shapes described at build time, so reading the bundled defaults as the first window opens builds no metadata by reflection.
        TypeInfoResolver       = RibbonLayoutJson.Default,
    };

    public RibbonLayoutService(string workspaceDir)
    {
        _path = Path.Combine(workspaceDir, "ribbon.json");
    }

    // ── Public API ────────────────────────────────────────────────────────

    public void Save(IEnumerable<RibbonEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var layout = new RibbonLayoutDto { Version = CurrentVersion, Items = entries.ToList() };
        File.WriteAllText(_path, JsonSerializer.Serialize(layout, _opts));
    }

    /// <summary>
    /// Returns <c>null</c> when no saved layout exists or the file is corrupt. Returned entries are
    /// pure metadata; they open via PageKind through the owning window.
    /// </summary>
    public List<RibbonEntry>? Load()
    {
        if (!File.Exists(_path)) return null;
        try { return Read(File.ReadAllText(_path))?.Select(Settled).ToList(); }
        catch { return null; }
    }

    /// <summary>
    /// Loads the shipped <c>Ribbon/default-ribbon.json</c> and expands known-folder
    /// tokens (<c>{Documents}</c>, <c>{Pictures}</c>, <c>{Videos}</c>, <c>{Music}</c>)
    /// in PageParams values.  Returns an empty list if the file is missing or corrupt.
    /// </summary>
    public static List<RibbonEntry> LoadDefaults()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Ribbon", "default-ribbon.json");
        if (!File.Exists(path)) return [];
        try { return Read(File.ReadAllText(path))?.Select(entry => Settled(ExpandTokens(entry))).ToList() ?? []; }
        catch { return []; }
    }

    /// <summary>The items of either version: an array is version 1, an object carries its version and items.</summary>
    internal static List<RibbonEntry>? Read(string json)
    {
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true });
        return root switch
        {
            JsonArray v1    => v1.Deserialize<List<RibbonEntry>>(_opts),
            JsonObject file => file.Deserialize<RibbonLayoutDto>(_opts)?.Items,
            _               => null,
        };
    }

    private static RibbonEntry ExpandTokens(RibbonEntry dto)
    {
        if (dto.PageParams is null) return dto;
        dto.PageParams = dto.PageParams.ToDictionary(
            kv => kv.Key,
            kv => kv.Value switch
            {
                "{Documents}" => NativeBinding.KnownFolders.PathOf(KnownFolderKind.Documents),
                "{Pictures}"  => NativeBinding.KnownFolders.PathOf(KnownFolderKind.Pictures),
                "{Videos}"    => NativeBinding.KnownFolders.PathOf(KnownFolderKind.Videos),
                "{Music}"     => NativeBinding.KnownFolders.PathOf(KnownFolderKind.Music),
                "{Desktop}"   => NativeBinding.KnownFolders.PathOf(KnownFolderKind.Desktop),
                "{Downloads}" => NativeBinding.KnownFolders.PathOf(KnownFolderKind.Downloads),
                var v         => v
            });
        return dto;
    }

    // ── DTO mapping ───────────────────────────────────────────────────────

    /// <summary>An entry as it is now: version 1's one colour becomes the icon and label's, and is not written back.</summary>
    private static RibbonEntry Settled(RibbonEntry entry)
    {
        entry.Foreground ??= entry.AccentColor;
        entry.AccentColor  = null;
        entry.HalfItems?.ForEach(half => Settled(half));
        return entry;
    }
}

// ── DTO ───────────────────────────────────────────────────────────────────────

internal sealed class RibbonLayoutDto
{
    public int                 Version { get; set; }
    public List<RibbonEntry>   Items   { get; set; } = [];
}

/// <summary>The ribbon file's types, generated at build time for <see cref="RibbonLayoutService"/>'s options.</summary>
[JsonSerializable(typeof(RibbonLayoutDto))]
[JsonSerializable(typeof(List<RibbonEntry>))]
internal sealed partial class RibbonLayoutJson : JsonSerializerContext;
