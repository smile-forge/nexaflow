using System.Text.Json;

namespace Nexaflow.Tests.Fixtures;

/// <summary>What a double-click on a file in the file pane does, for a journey to see it done.</summary>
public abstract record DoubleClickOutcome
{
    private DoubleClickOutcome() { }

    /// <summary>The file opens in a tab of its own, whose view carries <paramref name="ViewerId"/>.</summary>
    public sealed record OpensIn(string ViewerId) : DoubleClickOutcome;

    /// <summary>The file pane goes into the file, as into a folder: an archive, a disk image.</summary>
    public sealed record BrowsedInPlace : DoubleClickOutcome;

    /// <summary>The file is handed on — run, installed, or given to the app Windows associates with it — and nothing of the app's
    /// shows it, so no journey double-clicks it.</summary>
    public sealed record HandedOn(string How) : DoubleClickOutcome;
}

/// <summary>
/// The bundled filemap (<c>default-filemap.json</c>) read as a journey needs it: the extension of a file's name it names, the
/// experience a double-click gives that extension, and what that does. <see cref="Outcomes"/> holds every experience a
/// double-click reaches — <c>JourneySuiteCoverageTests</c> holds it to that — so an experience is placed here before any journey
/// meets it.
/// </summary>
public static class BundledFileMap
{
    /// <summary>The filemap the app ships.</summary>
    public static string FilePath => Path.Combine(TestSampleData.RepoRoot, "src", "Nexaflow.Features", "Nexaflow.Features.WindowsFileSystem",
                                                  "FileActions", "default-filemap.json");

    /// <summary>What a double-click does, by the experience it reaches.</summary>
    public static readonly IReadOnlyDictionary<string, DoubleClickOutcome> Outcomes = new Dictionary<string, DoubleClickOutcome>(StringComparer.Ordinal)
    {
        ["/archive"]            = new DoubleClickOutcome.BrowsedInPlace(),
        ["/audio"]              = new DoubleClickOutcome.OpensIn("AudioView"),
        ["/binary"]             = new DoubleClickOutcome.OpensIn("HexView"),
        ["/binary/executable"]  = new DoubleClickOutcome.HandedOn("run"),
        ["/binary/installer"]   = new DoubleClickOutcome.HandedOn("installed"),

        ["/dicom"]              = new DoubleClickOutcome.OpensIn("DicomView"),
        ["/disk"]               = new DoubleClickOutcome.BrowsedInPlace(),
        ["/disk/mountable"]     = new DoubleClickOutcome.BrowsedInPlace(),

        ["/document/pdf/read"]  = new DoubleClickOutcome.OpensIn("PdfView"),
        ["/document/odt"]       = new DoubleClickOutcome.OpensIn("WritingView"),
        ["/document/rtf"]       = new DoubleClickOutcome.OpensIn("WritingView"),
        ["/document/docx"]      = new DoubleClickOutcome.OpensIn("WritingView"),
        ["/email"]              = new DoubleClickOutcome.OpensIn("EmailView"),
        ["/font"]               = new DoubleClickOutcome.OpensIn("FontView"),
        ["/hdf5"]               = new DoubleClickOutcome.OpensIn("Hdf5View"),
        ["/image"]              = new DoubleClickOutcome.OpensIn("ImageView"),
        ["/image/edit"]         = new DoubleClickOutcome.OpensIn("ImageEditView"),
        ["/model3d"]            = new DoubleClickOutcome.OpensIn("Model3DView"),
        ["/notebook"]           = new DoubleClickOutcome.OpensIn("NotebookView"),
        ["/svg"]                = new DoubleClickOutcome.OpensIn("SvgView"),
        ["/tabular"]            = new DoubleClickOutcome.OpensIn("TabularView"),
        ["/text"]               = new DoubleClickOutcome.OpensIn("TextView"),
        ["/text/code"]          = new DoubleClickOutcome.OpensIn("CodeView"),
        ["/text/html"]          = new DoubleClickOutcome.OpensIn("Web_View"),
        ["/text/json"]          = new DoubleClickOutcome.OpensIn("JsonView"),
        ["/text/log"]           = new DoubleClickOutcome.OpensIn("LogView"),
        ["/text/markdown"]      = new DoubleClickOutcome.OpensIn("WritingView"),
        // A tune opens on a Writing page, as the one fenced block it is.
        ["/text/music"]         = new DoubleClickOutcome.OpensIn("WritingView"),
        ["/video"]              = new DoubleClickOutcome.OpensIn("VideoView"),
    };

    private static readonly Lazy<IReadOnlyDictionary<string, string>> ByExtension = new(Read);

    /// <summary>The extension the filemap names that <paramref name="fileName"/> ends in — the longest, so <c>a.tar.gz</c> is
    /// <c>.tar.gz</c> — or null where it names none.</summary>
    public static string? ExtensionOf(string fileName)
        => ByExtension.Value.Keys.Where(extension => fileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase)
                                                     && fileName.Length > extension.Length)
                                 .MaxBy(extension => extension.Length);

    /// <summary>What a double-click on <paramref name="fileName"/> does, or null where the filemap names nothing it ends in.</summary>
    public static DoubleClickOutcome? OutcomeOf(string fileName)
        => ExtensionOf(fileName) is { } extension && Outcomes.TryGetValue(ByExtension.Value[extension], out var outcome) ? outcome : null;

    /// <summary>Every extension a double-click shows in the app — in a viewer of its own or browsed in place: the viewer items of the
    /// journey suites.</summary>
    public static IReadOnlySet<string> ShownExtensions()
        => ByExtension.Value.Where(pair => Outcomes.TryGetValue(pair.Value, out var outcome) && outcome is not DoubleClickOutcome.HandedOn)
                            .Select(pair => pair.Key)
                            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The experiences a double-click reaches that <see cref="Outcomes"/> has no row for, and its rows that none reaches.</summary>
    public static IReadOnlyList<string> Unplaced()
    {
        var reached = ByExtension.Value.Values.ToHashSet(StringComparer.Ordinal);
        return [.. reached.Where(experience => !Outcomes.ContainsKey(experience)).Order().Select(experience => $"{experience} — reached, and not placed"),
                .. Outcomes.Keys.Where(experience => !reached.Contains(experience)).Order().Select(experience => $"{experience} — placed, and reached by nothing")];
    }

    /// <summary>
    /// Each extension the filemap names by extension, with the experience a double-click gives it: the deepest of those naming it,
    /// as the app's opener breaks a tie between rules matched as closely. The fallback (<c>/</c>) is no experience of its own.
    /// </summary>
    private static IReadOnlyDictionary<string, string> Read()
    {
        using var map = JsonDocument.Parse(File.ReadAllText(FilePath));
        var byExtension = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var rule in map.RootElement.EnumerateArray())
        {
            var experience = rule.GetProperty("ExperienceId").GetString()!;
            if (experience == "/") continue;
            foreach (var criterion in rule.GetProperty("Criteria").EnumerateArray())
            {
                if (criterion.GetProperty("Type").GetString() != "Extension"
                    || criterion.GetProperty("Value").GetString() is not { } value || !value.StartsWith("*.", StringComparison.Ordinal)) continue;

                var extension = value[1..].ToLowerInvariant();
                if (!byExtension.TryGetValue(extension, out var held) || Depth(experience) > Depth(held)) byExtension[extension] = experience;
            }
        }
        return byExtension;
    }

    private static int Depth(string experience) => experience.Split('/', StringSplitOptions.RemoveEmptyEntries).Length;
}
