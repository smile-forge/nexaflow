using System.ComponentModel;
using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Executable.Models;
using Nexaflow.Features.Executable.Services;

namespace Nexaflow.Features.Executable.ViewModels;

/// <summary>
/// What the assistant can do on the inspector beyond searching it: go to a section as the left rail does, read a section's whole report —
/// including the tabs whose work is lazy, which the model would otherwise not see until the user opened them — open up the import graph,
/// extract the resources (a write, so approved) and run the antivirus scan.
/// </summary>
public sealed partial class ExecutableViewModel
{
    private const int DefaultReadLines = 200;
    private const int MaxReadLines = 2000;

    private static readonly TimeSpan LazyWork = TimeSpan.FromSeconds(60);

    /// <summary>The section a name the model gives means, or null: <c>.NET</c>, <c>dotnet</c> and <c>imports</c> all find theirs.</summary>
    private static string? SectionNamed(string? name)
    {
        var letters = new string((name ?? string.Empty).Where(char.IsLetter).ToArray()).ToLowerInvariant();
        return letters switch
        {
            "overview"                                => Sections.Overview,
            "importsexports" or "imports" or "exports" => Sections.ImportsExports,
            "dependencies" or "dependency"            => Sections.Dependencies,
            "resources"                               => Sections.Resources,
            "manifest"                                => Sections.Manifest,
            "dotnet" or "net"                         => Sections.Dotnet,
            "strings"                                 => Sections.Strings,
            "analysis"                                => Sections.Analysis,
            _                                         => null,
        };
    }

    private const string SectionNames = "overview, imports_exports, dependencies, resources, manifest, dotnet, strings, analysis";

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new DelegateClientTool(
            "show_section",
            "Open one of the inspector's sections on the user's screen, as the rail on its left does. For 'strings' pass min_length to sweep for "
          + "runs of at least that many characters; for 'manifest' pass raw_manifest to see the XML as written rather than decoded.",
            [
                new ClientToolParameter("section", $"One of: {SectionNames}."),
                new ClientToolParameter("min_length", "Strings only: the shortest run to list.", Required: false, Type: "number"),
                new ClientToolParameter("raw_manifest", "Manifest only: true for the XML as written, false for the decoded cards.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                if (SectionNamed(ToolArgs.Str(args, "section", "tab", "name")) is not { } section)
                    return ToolResult.Error($"Unknown section. Use one of: {SectionNames}.");
                int? minimum = ToolArgs.IntOrNull(args, "min_length");
                bool? raw = args.ContainsKey("raw_manifest") ? ToolArgs.Bool(args, "raw_manifest") : null;
                if (minimum is < 1) return ToolResult.Error("'min_length' must be at least 1.");

                return await _shell.RunOnUiAsync(() =>
                {
                    if (!IsLoaded) return Task.FromResult(ToolResult.Error(LoadError is { Length: > 0 } ? LoadError : "The file is still being read."));
                    if (section == Sections.Dotnet && !IsManaged) return Task.FromResult(ToolResult.Error("This is not a .NET image, so it has no .NET section."));

                    // Set before the tab opens, the sweep it starts then being the one at that length; once swept, as the Rescan button does.
                    bool swept = _stringsRequested;
                    if (section == Sections.Strings && minimum is { } length && length != MinimumStringLength && !swept) MinimumStringLength = length;
                    SelectedSection = section;
                    if (section == Sections.Strings && minimum is { } wanted && swept && wanted != MinimumStringLength)
                    {
                        MinimumStringLength = wanted;
                        RefreshStrings();
                    }
                    if (section == Sections.Manifest && raw is { } rawXml) ShowRawManifest = rawXml;

                    return Task.FromResult(ToolResult.Ok($"showing {section}", $"Showing the {section} section."));
                });
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "read_section",
            "Read everything one section of the inspector holds, however much is off screen, without moving the user's view. The strings, "
          + "dependencies and analysis are worked out the first time they are asked for, so allow a moment. 'filter' keeps the lines holding that text.",
            [
                new ClientToolParameter("section", $"One of: {SectionNames}."),
                new ClientToolParameter("filter", "Keep only lines containing this text (not case-sensitive).", Required: false),
                new ClientToolParameter("limit", $"How many lines to return (default {DefaultReadLines}, most {MaxReadLines}).", Required: false, Type: "number"),
                new ClientToolParameter("module", "Dependencies only: a module's name, for what it is and which of its functions the importer uses.", Required: false),
            ],
            ToolSafety.SafeOperation,
            async (args, ct) =>
            {
                if (SectionNamed(ToolArgs.Str(args, "section", "tab", "name")) is not { } section)
                    return ToolResult.Error($"Unknown section. Use one of: {SectionNames}.");
                var filter = ToolArgs.Str(args, "filter", "query", "contains");
                int limit = Math.Clamp(ToolArgs.Int(args, "limit", DefaultReadLines), 1, MaxReadLines);
                var module = ToolArgs.Str(args, "module", "name_of_module");

                await Loaded;
                if (await _shell.RunOnUiAsync(() => Task.FromResult(_report is not { Image.IsPe: true }))) return ToolResult.Error(GetContext());
                if (section == Sections.Dotnet && !IsManaged) return ToolResult.Error("This is not a .NET image, so it has no .NET section.");

                await _shell.RunOnUiAsync(() => EnsureSectionLoaded(section));
                if (!await ReadyAsync(() => SectionIsReady(section), ct)) return ToolResult.Error($"The {section} section did not finish being worked out.");

                var lines = await _shell.RunOnUiAsync(() => Task.FromResult(LinesOf(section, module)));
                if (filter is { Length: > 0 }) lines = lines.Where(line => line.Contains(filter, StringComparison.OrdinalIgnoreCase)).ToList();
                var body = new StringBuilder();
                foreach (var line in lines.Take(limit)) body.AppendLine(line);
                if (lines.Count > limit) body.AppendLine($"({lines.Count - limit:N0} more line(s); raise 'limit' or narrow with 'filter'.)");
                if (lines.Count == 0) body.AppendLine(filter is { Length: > 0 } ? "No lines match." : "The section is empty.");

                return ToolResult.Ok($"read {Math.Min(lines.Count, limit):N0} of {lines.Count:N0} line(s) of {section}", body.ToString());
            }),

        new DelegateClientTool(
            "show_dependency",
            "Work the import graph on the dependencies tab: pick a module to see its detail, open ('expand') or close it up, or collapse "
          + "everything back to the first level. Opens the tab. read_section with the module's name says what was found.",
            [
                new ClientToolParameter("module", "The module's name, as the tree names it (e.g. kernel32.dll).", Required: false),
                new ClientToolParameter("expand", "true to open the module up, false to close it (default: only pick it).", Required: false, Type: "boolean"),
                new ClientToolParameter("collapse_all", "true to close everything back to the first level.", Required: false, Type: "boolean"),
            ],
            ToolSafety.SafeOperation,
            async (args, ct) =>
            {
                var module = ToolArgs.Str(args, "module", "name");
                bool collapseAll = ToolArgs.Bool(args, "collapse_all");
                bool? expand = args.ContainsKey("expand") ? ToolArgs.Bool(args, "expand") : null;
                if (!collapseAll && module is not { Length: > 0 }) return ToolResult.Error("Give a 'module' to pick, or 'collapse_all'.");

                await Loaded;
                if (await _shell.RunOnUiAsync(() => Task.FromResult(_report is not { Image.IsPe: true }))) return ToolResult.Error(GetContext());

                await _shell.RunOnUiAsync(() => { SelectedSection = Sections.Dependencies; });
                if (!await ReadyAsync(() => DependenciesAreWalked, ct)) return ToolResult.Error("The import graph did not finish being walked.");

                if (collapseAll)
                {
                    await _shell.RunOnUiAsync(() => CollapseDependencies());
                    await Task.Yield();
                    if (!await ReadyAsync(() => DependenciesAreWalked && DependencyNodes.Count > 0, ct)) return ToolResult.Error("The import graph did not finish being walked.");
                }

                if (module is not { Length: > 0 }) return ToolResult.Ok("collapsed", "Collapsed the import graph to its first level.");

                if (expand is { } open)
                {
                    var before = _dependencyGraph;
                    await _shell.RunOnUiAsync(() => { if (open) ExpandModule(module); else CollapseModule(module); });
                    if (!ReferenceEquals(before, _dependencyGraph) || Dependencies.Walking)
                        await ReadyAsync(() => !ReferenceEquals(before, _dependencyGraph) && DependenciesAreWalked, ct);
                    else
                        await ReadyAsync(() => DependenciesAreWalked && !ReferenceEquals(before, _dependencyGraph), ct, TimeSpan.FromSeconds(2));
                }

                return await _shell.RunOnUiAsync(() =>
                {
                    SelectDependency(module);
                    return Task.FromResult(SelectedDependency is { } picked
                        ? ToolResult.Ok($"picked {picked.Name}", $"{picked.Name}: {DependencyRows.Describe(picked, SelectedDependencyIsRoot)}")
                        : ToolResult.Error($"No module named '{module}' is in the graph as far as it is opened. read_section dependencies lists what is."));
                });
            }) { OnScreenOnly = true },

        new DelegateClientTool(
            "extract_resources",
            "Write every resource of the program (icons, dialogs, strings, version info, ...) as files into a folder that already exists. Writes files, so the user is asked first.",
            [ new ClientToolParameter("folder", "The full path of an existing folder to write them into.") ],
            ToolSafety.RequiresApproval,
            async (args, ct) =>
            {
                var folder = ToolArgs.Str(args, "folder", "path", "destination");
                if (folder is not { Length: > 0 } || !Path.IsPathFullyQualified(folder)) return ToolResult.Error("'folder' must be a full path.");
                if (!await _vfs.IsDirectoryAsync(folder, ct)) return ToolResult.Error($"There is no folder {folder}.");
                await Loaded;
                if (Image is null || ResourceNodes.Count == 0) return ToolResult.Error("The program has no resources to extract.");

                var (written, failed) = await _shell.RunOnUiAsync(() => WriteAllResourcesAsync(folder));
                return failed == 0
                    ? ToolResult.Ok($"extracted {written} resource(s)", $"Wrote {written} resource file(s) into {folder}.")
                    : ToolResult.Error($"extracted {written}, {failed} failed", $"Wrote {written} resource file(s) into {folder}; {failed} could not be written.");
            }),

        new DelegateClientTool(
            "scan_with_antivirus",
            "Hand the file to the antivirus product installed on this machine (through AMSI) and say what it answered. Opens nothing and changes nothing in the file.",
            [],
            ToolSafety.SafeOperation,
            async (_, ct) =>
            {
                await Loaded;
                if (await _shell.RunOnUiAsync(() => Task.FromResult(_report is not { Image.IsPe: true }))) return ToolResult.Error(GetContext());

                await _shell.RunOnUiAsync(() => { SelectedSection = Sections.Analysis; ScanWithAntivirus(); });
                if (!await ReadyAsync(() => !ScanRunning, ct)) return ToolResult.Error("The scan did not finish.");

                var said = await _shell.RunOnUiAsync(() => Task.FromResult(ScanResult ?? string.Empty));
                return ToolResult.Ok("scanned", said);
            }) { OnScreenOnly = true },
    ];

    private bool DependenciesAreWalked => !Dependencies.Walking && Dependencies.Graph is not null && ReferenceEquals(_dependencyGraph, Dependencies.Graph);

    private bool SectionIsReady(string section) => section switch
    {
        Sections.Strings      => _stringsRequested && !StringsLoading,
        Sections.Dependencies => DependenciesAreWalked,
        Sections.Analysis     => _signatureRequested && !SignatureLoading,
        _                     => true,
    };

    /// <summary>Holds on, off the UI thread, until <paramref name="done"/> — asked of the UI thread — says so, or the time is up.</summary>
    private async Task<bool> ReadyAsync(Func<bool> done, CancellationToken ct, TimeSpan? within = null)
    {
        var until = DateTime.UtcNow + (within ?? LazyWork);
        while (DateTime.UtcNow < until)
        {
            if (await _shell.RunOnUiAsync(() => Task.FromResult(done()))) return true;
            await Task.Delay(40, ct);
        }
        return false;
    }

    /// <summary>The section as the text a model reads: cards as titled lists, trees indented, tables a row a line.</summary>
    private List<string> LinesOf(string section, string? module)
    {
        var lines = new List<string>();
        switch (section)
        {
            case Sections.Overview:
                Cards(lines, OverviewCards);
                Heading(lines, "Sections"); Nodes(lines, SectionNodes);
                Heading(lines, "Relocations", RelocationSummary); Rows(lines, RelocationRows);
                break;
            case Sections.ImportsExports:
                Heading(lines, "Imports", ImportSummary); Nodes(lines, ImportNodes);
                Heading(lines, "Exports", ExportSummary); Rows(lines, ExportRows);
                if (ComSummary is { Length: > 0 } com) lines.Add(com);
                break;
            case Sections.Dependencies:
                Heading(lines, "Dependencies", DependencySummary); Nodes(lines, DependencyNodes);
                if (module is { Length: > 0 } && _dependencyGraph is { } graph)
                {
                    if (DependencyRows.Find(graph, module) is { } node)
                    {
                        lines.Add(string.Empty);
                        lines.Add($"## {node.Name}");
                        lines.Add(DependencyRows.Describe(node, ReferenceEquals(node, graph.Root)));
                        lines.Add(DependencyRows.FunctionsCaption(node, ReferenceEquals(node, graph.Root)));
                        lines.AddRange(node.ImportedFunctions.Select(function => $"  {function}"));
                    }
                    else lines.Add($"No module named '{module}' is in the graph as far as it is opened.");
                }
                break;
            case Sections.Resources:
                Heading(lines, "Resources", ResourceSummary); Nodes(lines, ResourceNodes);
                break;
            case Sections.Manifest:
                Cards(lines, ManifestCards);
                if (_report is { HasManifest: true } report) { Heading(lines, "Manifest as written"); lines.AddRange(report.ManifestXml.Split('\n').Select(line => line.TrimEnd('\r'))); }
                else lines.Add("The program carries no manifest.");
                break;
            case Sections.Dotnet:
                Cards(lines, DotnetCards);
                break;
            case Sections.Strings:
                Heading(lines, "Strings", StringSummary);
                foreach (var row in _strings.Rows) lines.Add($"{row.Label}: {row.FullText ?? row.Value}");
                break;
            case Sections.Analysis:
                Cards(lines, AnalysisCards);
                Heading(lines, "Entropy", EntropySummary);
                Heading(lines, "Findings"); Rows(lines, Diagnostics);
                if (ScanResult is { Length: > 0 } scan) lines.Add($"Antivirus scan: {scan}");
                break;
        }
        return lines;
    }

    private static void Heading(List<string> lines, string title, string? summary = null)
    {
        if (lines.Count > 0) lines.Add(string.Empty);
        lines.Add($"## {title}");
        if (summary is { Length: > 0 }) lines.Add(summary);
    }

    private static void Cards(List<string> lines, IEnumerable<InspectorCard> cards)
    {
        foreach (var card in cards)
        {
            Heading(lines, card.Title);
            if (card.Note is { Length: > 0 } note) lines.Add(note);
            Rows(lines, card.Rows);
        }
    }

    private static void Rows(List<string> lines, IEnumerable<InspectorRow> rows)
    {
        foreach (var row in rows)
            lines.Add($"{row.Label}: {row.FullText ?? row.Value}" + (row.Detail is { Length: > 0 } detail ? $" ({detail})" : string.Empty)
                      + (row.Position is { } position ? $" [at 0x{position:X}]" : string.Empty));
    }

    private static void Nodes(List<string> lines, IEnumerable<InspectorNode> nodes, int depth = 0)
    {
        foreach (var node in nodes)
        {
            lines.Add($"{new string(' ', depth * 2)}{node.Label}" + (node.Detail is { Length: > 0 } detail ? $" - {detail}" : string.Empty));
            Nodes(lines, node.Children, depth + 1);
        }
    }
}
