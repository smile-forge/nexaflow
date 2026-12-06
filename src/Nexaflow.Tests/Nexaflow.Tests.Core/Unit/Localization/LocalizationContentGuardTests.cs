using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Nexaflow.Features.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// Keeps the language packs' sources honest where the build cannot. Every help page can be reached — it names a page
/// kind its own project registers, or a page that can be reached links to it — because a typo, or a page kind that
/// moved feature, would otherwise leave a help page nothing ever opens. Core alone owns the index. Every picture a
/// help page shows is in the pack. Every UI string the code asks for exists in English, under the area of the project
/// asking. And no translation carries a key or a page English lacks.
/// </summary>
[TestClass]
[NoCoverage("repo guard over the language-pack sources, not a product behaviour")]
public partial class LocalizationContentGuardTests
{
    private const string CoreProject = "Nexaflow.Core";

    /// <summary>
    /// Every help page can be opened: it either names a page kind its own project registers, or a page that can be
    /// opened links to it. A page in neither set is one nothing ever reaches — a typo, or a page kind that moved feature.
    /// </summary>
    [TestMethod]
    public void EveryHelpPage_NamesAPageKind_OrIsLinkedToFromOneThatDoes()
    {
        var registered = RegisteredPageKinds();
        var problems = ReachableTopics() is var reachable
            ? HelpPages()
                .Where(p => !reachable.Contains((p.Project, p.Language, p.Topic)))
                .Select(p => $"{p.Path}: '{p.Topic}' is not a page kind {p.Project} registers " +
                             $"(it registers: {string.Join(", ", registered.GetValueOrDefault(p.Project) ?? [])}), " +
                             "and no help page links to it")
                .ToList()
            : [];

        Assert.AreEqual(0, problems.Count, string.Join("\n", problems));
    }

    // Every help page there is a way into: the ones a project registers as a page kind, and Core's index, plus
    // everything those link on to, followed as far as it goes. That is how a topic too big for one page — Markdown's
    // diagrams, codes and chemistry — reaches its sub-pages without each of them having to be a page kind of its own.
    private static HashSet<(string Project, string Language, string Topic)> ReachableTopics()
    {
        var registered = RegisteredPageKinds();
        var pages = HelpPages().ToDictionary(p => (p.Project, p.Language, p.Topic));

        var reached = new HashSet<(string Project, string Language, string Topic)>(
            pages.Keys.Where(k => k.Topic == "index" || (registered.GetValueOrDefault(k.Project)?.Contains(k.Topic) ?? false)));

        var queue = new Queue<(string Project, string Language, string Topic)>(reached);
        while (queue.Count > 0)
        {
            var from = queue.Dequeue();
            foreach (var topic in LinksOn(pages[from].Path))
            {
                var next = (from.Project, from.Language, topic);
                if (pages.ContainsKey(next) && reached.Add(next)) queue.Enqueue(next);
            }
        }

        return reached;
    }

    // The topics a help page links to, read as HelpLibrary.TopicFromLink reads them: help:Topic, or a plain Topic.md
    // beside it. Fenced samples are skipped, so a page showing the syntax is not a link.
    private static IEnumerable<string> LinksOn(string path)
    {
        foreach (Match match in HelpLinks().Matches(OutsideCode(File.ReadAllText(path))))
        {
            var target = match.Groups[1].Value;
            if (target.StartsWith("help:", StringComparison.OrdinalIgnoreCase)) target = target[5..];

            target = target.Split('#')[0].Trim().Replace('\\', '/').Split('/')[^1];
            if (target.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) target = target[..^3];
            if (target.Length > 0) yield return target;
        }
    }

    [GeneratedRegex(@"\]\(\s*<?(help:[^)\s>]+|[^)\s>:]+\.md)", RegexOptions.IgnoreCase)]
    private static partial Regex HelpLinks();

    [TestMethod]
    public void OnlyCoreShipsAnIndex_AndNoLanguageHasATopicTwice()
    {
        var pages = HelpPages().ToList();

        var strayIndex = pages.Where(p => p.Topic == "index" && p.Project != CoreProject).Select(p => p.Path).ToList();
        Assert.AreEqual(0, strayIndex.Count, "only Core ships help/index.md:\n" + string.Join("\n", strayIndex));

        var duplicates = pages.GroupBy(p => (p.Language, Topic: p.Topic.ToLowerInvariant()))
                              .Where(g => g.Count() > 1)
                              .Select(g => $"{g.Key.Language}/{g.Key.Topic}: {string.Join(", ", g.Select(p => p.Project))}")
                              .ToList();
        Assert.AreEqual(0, duplicates.Count, "one help page per page kind:\n" + string.Join("\n", duplicates));
    }

    [TestMethod]
    public void EveryPictureAHelpPageShows_IsInItsProjectsPack()
    {
        var problems = new List<string>();
        foreach (var page in HelpPages())
        {
            var root = Path.GetFullPath(Path.Combine(page.Project == CoreProject ? CoreRoot() : ProjectRoot(page), "Localization", page.Language))
                       + Path.DirectorySeparatorChar;
            foreach (Match m in ImageRef().Matches(OutsideCode(File.ReadAllText(page.Path))))
            {
                var src = m.Groups[1].Value;
                if (src.Contains(':')) continue;   // remote: never loaded, shows its alt text by design
                var resolved = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(page.Path)!, Uri.UnescapeDataString(src)));
                if (!resolved.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                    problems.Add($"{page.Path}: '{src}' reaches outside its project's Localization/{page.Language}/");
                else if (!File.Exists(resolved))
                    problems.Add($"{page.Path}: '{src}' does not exist");
            }
        }
        Assert.AreEqual(0, problems.Count, string.Join("\n", problems));
    }

    [TestMethod]
    public void EveryStringKeyInUse_ExistsInEnglish_UnderItsProjectsArea()
    {
        var tables = StringTables().Where(t => t.Language == "en").ToDictionary(t => t.Project, t => t.Keys);
        var problems = new List<string>();

        foreach (var (project, file, key) in KeysInUse())
        {
            if (!AreasOf(project).Contains(key.Split('.')[0]))
                problems.Add($"{file}: '{key}' is not in {project}'s area ({string.Join("/", AreasOf(project))})");
            else if (!SeenBy(project).Any(seen => tables.TryGetValue(seen, out var keys) && keys.Contains(key)))
                problems.Add($"{file}: '{key}' is missing from {project}/Localization/en/strings.json, and from every project it references");
        }

        foreach (var table in StringTables())
            foreach (var key in table.Keys.Where(k => !AreasOf(table.Project).Contains(k.Split('.')[0])))
                problems.Add($"{table.Path}: '{key}' is outside {table.Project}'s area");

        var twice = StringTables().Where(t => t.Language == "en")
            .SelectMany(t => t.Keys.Select(k => (Key: k, t.Project)))
            .GroupBy(x => x.Key).Where(g => g.Count() > 1 && !Twinned([.. g.Select(x => x.Project)]))
            .Select(g => $"'{g.Key}' is defined by {string.Join(" and ", g.Select(x => x.Project))}");
        problems.AddRange(twice);
        problems.AddRange(TwinsSayingOtherwise());

        Assert.AreEqual(0, problems.Count, string.Join("\n", problems));
    }

    [TestMethod]
    public void NoTranslationHasAKeyOrAPageEnglishLacks()
    {
        var english = StringTables().Where(t => t.Language == "en").ToDictionary(t => t.Project, t => t.Keys);
        var englishPages = HelpPages().Where(p => p.Language == "en").Select(p => (p.Project, p.Topic)).ToHashSet();

        var problems = StringTables()
            .Where(t => t.Language != "en")
            .SelectMany(t => t.Keys.Where(k => !english.GetValueOrDefault(t.Project, []).Contains(k))
                                   .Select(k => $"{t.Path}: '{k}' has no English original"))
            .Concat(HelpPages().Where(p => p.Language != "en" && !englishPages.Contains((p.Project, p.Topic)))
                               .Select(p => $"{p.Path}: no English help page to translate"))
            .ToList();

        Assert.AreEqual(0, problems.Count, string.Join("\n", problems));
    }

    [TestMethod]
    public void EveryLocateLink_NamesAnAutomationIdTheAppDeclares()
    {
        var (exact, patterns) = DeclaredAutomationIds();
        var problems = new List<string>();

        foreach (var page in HelpPages())
            foreach (Match link in LocateLinks().Matches(OutsideCode(File.ReadAllText(page.Path))))
                foreach (var id in link.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    if (!exact.Contains(id) && !patterns.Any(p => p.IsMatch(id)))
                        problems.Add($"{page.Path}: locate:{id}");

        Assert.AreEqual(0, problems.Count,
                        "a \"show me\" link can only point at a control the app gives an AutomationId — these name none:\n"
                      + string.Join("\n", problems));
    }

    // Every AutomationId a view gives a control: a literal in XAML or in code; a shape, where code joins a prefix to data
    // ("Ribbon_" + label, $"TabItem_{kind}"), which stands for every id of that shape; and the search chip's five, composed
    // from each PagePrefix a view hands it.
    private static (HashSet<string> Exact, List<Regex> Patterns) DeclaredAutomationIds()
    {
        var exact = new HashSet<string>(StringComparer.Ordinal);
        var patterns = new List<Regex>();

        foreach (var project in ProjectDirs())
        {
            foreach (var file in MarkupFiles(project))
            {
                var xaml = XmlComment().Replace(File.ReadAllText(file), "");
                foreach (Match m in XamlAutomationId().Matches(xaml))
                {
                    var id = m.Groups[1].Value.Trim();
                    if (!id.StartsWith('{')) exact.Add(id);   // a markup extension is a run-time value, not an id
                }
                foreach (Match m in ChipPagePrefix().Matches(xaml))
                    foreach (var part in ChipIds)
                        exact.Add(m.Groups[1].Value + part);
            }

            foreach (var file in SourceFiles(project, "*.cs"))
                foreach (Match m in CodeAutomationId().Matches(LineComment().Replace(File.ReadAllText(file), "")))
                {
                    var written = m.Groups[1].Value.Trim();
                    if (LiteralId().Match(written) is { Success: true } literal) exact.Add(literal.Groups[1].Value);
                    else if (PrefixedId().Match(written) is { Success: true } prefixed)
                        patterns.Add(new Regex("^" + Regex.Escape(prefixed.Groups[1].Value) + ".+$"));
                    else if (InterpolatedId().Match(written) is { Success: true } interpolated)
                        patterns.Add(new Regex("^" + string.Join(".+", Hole().Split(interpolated.Groups[1].Value).Select(Regex.Escape)) + "$"));
                }
        }
        return (exact, patterns);
    }

    private static readonly string[] ChipIds =
        ["_SearchStatus", "_SearchMatchCount", "_SearchPrevious", "_SearchNext", "_SearchClear"];

    [GeneratedRegex(@"\]\(\s*<?locate:([^)\s>]+)", RegexOptions.IgnoreCase)]
    private static partial Regex LocateLinks();

    [GeneratedRegex(@"AutomationProperties\.AutomationId\s*=\s*""([^""]+)""")]
    private static partial Regex XamlAutomationId();

    [GeneratedRegex(@"SearchStatusChip[^>]*?PagePrefix\s*=\s*""([^""{]+)""")]
    private static partial Regex ChipPagePrefix();

    [GeneratedRegex(@"AutomationProperties\.SetAutomationId\(\s*[^,]+,\s*([^;]+?)\)\s*;")]
    private static partial Regex CodeAutomationId();

    [GeneratedRegex(@"^""([^""]+)""$")]
    private static partial Regex LiteralId();

    [GeneratedRegex(@"^""([^""]+)""\s*\+")]
    private static partial Regex PrefixedId();

    [GeneratedRegex(@"^\$""([^""]*)""$")]
    private static partial Regex InterpolatedId();

    [GeneratedRegex(@"\{[^}]*\}")]
    private static partial Regex Hole();

    // ── What the source holds ─────────────────────────────────────────────

    private sealed record HelpPage(string Project, string Language, string Topic, string Path, string ProjectDir);

    private sealed record StringTable(string Project, string Language, string Path, HashSet<string> Keys, IReadOnlyDictionary<string, string> Texts);

    // Every project directory: src/<name>/ and src/<group>/<name>/, test projects excepted — the same two depths
    // LanguagePack.targets gathers from.
    private static IEnumerable<string> ProjectDirs()
    {
        var src = Path.Combine(RepoRoot(), "src");
        return Directory.GetDirectories(src)
            .Where(d => Path.GetFileName(d) != "Nexaflow.Tests")
            .SelectMany(d => Directory.GetDirectories(d).Prepend(d));
    }

    private static IEnumerable<HelpPage> HelpPages()
    {
        foreach (var project in ProjectDirs())
        {
            var localization = Path.Combine(project, "Localization");
            if (!Directory.Exists(localization)) continue;
            foreach (var language in Directory.GetDirectories(localization))
            {
                var help = Path.Combine(language, "help");
                if (!Directory.Exists(help)) continue;
                foreach (var file in Directory.GetFiles(help, "*.md"))
                    yield return new HelpPage(Path.GetFileName(project), Path.GetFileName(language),
                                              Path.GetFileNameWithoutExtension(file), file, project);
            }
        }
    }

    private static IEnumerable<StringTable> StringTables()
    {
        foreach (var project in ProjectDirs())
        {
            var localization = Path.Combine(project, "Localization");
            if (!Directory.Exists(localization)) continue;
            foreach (var language in Directory.GetDirectories(localization))
            {
                var path = Path.Combine(language, "strings.json");
                if (!File.Exists(path)) continue;
                using var doc = JsonDocument.Parse(File.ReadAllText(path),
                    new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                var texts = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty, StringComparer.Ordinal);
                yield return new StringTable(Path.GetFileName(project), Path.GetFileName(language), path, [.. texts.Keys], texts);
            }
        }
    }

    // Every literal key the code asks for: {loc:Str Key} in XAML, Str.Get("Key") / Str.Format("Key", …) in C#.
    // Comments are skipped, so a doc comment showing the syntax is not a use.
    private static IEnumerable<(string Project, string File, string Key)> KeysInUse()
    {
        foreach (var project in ProjectDirs())
        {
            foreach (var file in MarkupFiles(project))
                foreach (Match m in XamlKey().Matches(XmlComment().Replace(File.ReadAllText(file), "")))
                    yield return (Path.GetFileName(project), file, m.Groups[1].Value);

            foreach (var file in SourceFiles(project, "*.cs"))
                foreach (Match m in CodeKey().Matches(LineComment().Replace(File.ReadAllText(file), "")))
                    yield return (Path.GetFileName(project), file, m.Groups[1].Value);
        }
    }

    // A project's own sources: not its build output, and not a nested project's (src/<group>/ holds several).
    private static IEnumerable<string> SourceFiles(string project, string pattern)
    {
        var nested = Directory.GetDirectories(project).Where(d => Directory.GetFiles(d, "*.*proj").Length > 0).ToHashSet();
        if (Directory.GetFiles(project, "*.*proj").Length == 0) yield break;   // a group folder, not a project
        foreach (var file in Directory.EnumerateFiles(project, pattern, SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(project, file);
            var first = rel.Split(Path.DirectorySeparatorChar)[0];
            if (first is "bin" or "obj" || nested.Contains(Path.Combine(project, first))) continue;
            yield return file;
        }
    }

    // A project's markup: WPF's .xaml and Avalonia's .axaml, which write a key ({loc:Str Key}) and an AutomationId the same way.
    private static IEnumerable<string> MarkupFiles(string project)
        => SourceFiles(project, "*.xaml").Concat(SourceFiles(project, "*.axaml"));

    // The areas a project's keys live under: its short name (Nexaflow.Features.Markdown → Markdown); the shell's projects — the
    // session, the assistant, the composition root and the app over them, and any project that is a shell project's twin — own the
    // shell's and the help pane's.
    private static HashSet<string> AreasOf(string project)
        => ShellProjects.Contains(project) || (WpfTwinOf(project) is { } twin && ShellProjects.Contains(twin))
            ? new(StringComparer.Ordinal) { "Shell", "Help" }
            : new(StringComparer.Ordinal) { project.Split('.')[^1] };

    private static readonly HashSet<string> ShellProjects = new(StringComparer.Ordinal)
        { CoreProject, "Nexaflow.Session", "Nexaflow.Assistant", "Nexaflow.Host" };

    // The projects whose tables a project's code may read a key from: its own, and every project it references, however far
    // down — a key lives with the lowest project that shows it, and what references that project shows it too.
    private static IReadOnlyCollection<string> SeenBy(string project)
    {
        var seen    = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Stack<string>([project]);
        while (pending.TryPop(out var next))
        {
            if (!seen.Add(next)) continue;
            if (WpfTwinOf(next) is { } twin) pending.Push(twin);
            if (ProjectFiles.Value.GetValueOrDefault(next) is not { } csproj) continue;
            foreach (Match reference in ProjectReference().Matches(File.ReadAllText(csproj)))
                pending.Push(Path.GetFileNameWithoutExtension(reference.Groups[1].Value.Replace('\\', '/').Split('/')[^1]));
        }
        return seen;
    }

    // A project ported to Avalonia names the WPF project it replaces in its own project file — <WpfTwin>Nexaflow.Core</WpfTwin> —
    // and is that project's twin: the same views saying the same words, under the same area. It reads the WPF one's table, and may
    // keep a copy of its own — the WPF project goes once the app runs on Avalonia, and its words must not go with it. A copy says what
    // its twin says (TwinsSayingOtherwise), so whichever of the two the language pack serves last, a reader sees one text. Declared
    // by the project, so a new port needs nothing of this guard.
    private static string? WpfTwinOf(string project) => DeclaredTwins.Value.GetValueOrDefault(project);

    // Whether the projects defining one key are an Avalonia project and its WPF twin, which may both define it.
    private static bool Twinned(IReadOnlyList<string> projects)
        => projects.Count == 2 && (WpfTwinOf(projects[0]) == projects[1] || WpfTwinOf(projects[1]) == projects[0]);

    // Every key an Avalonia project and its WPF twin both define, in a language both carry, that they word differently: the
    // pack merges every table into one, so a twin's copy that drifted would leave which one a reader sees to the order they load in.
    private static IEnumerable<string> TwinsSayingOtherwise()
    {
        var tables = StringTables().ToList();

        foreach (var avalonia in tables)
        {
            if (WpfTwinOf(avalonia.Project) is not { } twin) continue;
            if (tables.FirstOrDefault(t => t.Project == twin && t.Language == avalonia.Language) is not { } wpf) continue;

            foreach (var (key, text) in avalonia.Texts)
                if (wpf.Texts.TryGetValue(key, out var said) && !string.Equals(said, text, StringComparison.Ordinal))
                    yield return $"{avalonia.Path}: '{key}' says \"{text}\" where {twin} says \"{said}\" — a twin's copy says what its twin says";
        }
    }

    [GeneratedRegex(@"<WpfTwin>\s*([^<\s]+)\s*</WpfTwin>")]
    private static partial Regex DeclaredTwin();

    // Each project's file, by its name.
    private static readonly Lazy<Dictionary<string, string>> ProjectFiles = new(() =>
        ProjectDirs().SelectMany(dir => Directory.GetFiles(dir, "*.csproj"))
                     .GroupBy(Path.GetFileNameWithoutExtension, StringComparer.Ordinal)
                     .ToDictionary(g => g.Key!, g => g.First(), StringComparer.Ordinal));

    // Each project that names a WPF twin (<WpfTwin> in its project file), with the twin it names. After ProjectFiles, which it reads.
    private static readonly Lazy<Dictionary<string, string>> DeclaredTwins = new(() =>
        ProjectFiles.Value
            .Select(p => (Project: p.Key, Twin: DeclaredTwin().Match(File.ReadAllText(p.Value))))
            .Where(p => p.Twin.Success)
            .ToDictionary(p => p.Project, p => p.Twin.Groups[1].Value.Trim(), StringComparer.Ordinal));

    [GeneratedRegex(@"<ProjectReference\s+Include=""([^""]+)""")]
    private static partial Regex ProjectReference();

    // Page kinds each project registers, by reflection over the assemblies beside this test — a const-backed
    // StaticPageKind (FileSystem's) is invisible to a text search.
    private static Dictionary<string, HashSet<string>> RegisteredPageKinds()
    {
        var kinds = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        var files = Directory.GetFiles(AppContext.BaseDirectory, "Nexaflow.Features.*.dll")
                             .Append(Path.Combine(AppContext.BaseDirectory, "NexaflowWpf.dll"));
        foreach (var file in files)
        {
            var assembly = Assembly.LoadFrom(file);
            var project  = assembly.GetName().Name == "NexaflowWpf" ? CoreProject : assembly.GetName().Name!;
            Type?[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types; }

            foreach (var type in types)
            {
                if (type is null || type.IsAbstract || !typeof(IPageRegistration).IsAssignableFrom(type)) continue;
                if (type.GetProperty("StaticPageKind", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is string kind)
                    (kinds.TryGetValue(project, out var set) ? set : kinds[project] = new(StringComparer.Ordinal)).Add(kind);
            }
        }
        return kinds;
    }

    private static string ProjectRoot(HelpPage page) => page.ProjectDir;

    private static string CoreRoot() => Path.Combine(RepoRoot(), "src", CoreProject);

    // Fenced code and inline code are samples, not the page's own pictures — the Markdown showcase is full of them.
    private static string OutsideCode(string markdown)
    {
        var kept = new List<string>();
        string? fence = null;
        foreach (var line in markdown.Split('\n'))
        {
            var trimmed = line.TrimStart();
            var run = FenceRun().Match(trimmed);
            if (fence is null && run.Success) { fence = run.Value; continue; }
            if (fence is not null)
            {
                if (run.Success && run.Value[0] == fence[0] && run.Value.Length >= fence.Length && trimmed.Trim() == run.Value)
                    fence = null;
                continue;
            }
            kept.Add(InlineCode().Replace(line, ""));
        }
        return string.Join('\n', kept);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Nexaflow.slnx")))
                return dir.FullName;

        throw new InvalidOperationException(
            $"Could not locate the repo root (no Nexaflow.slnx above '{AppContext.BaseDirectory}').");
    }

    [GeneratedRegex(@"!\[[^\]]*\]\(\s*<?([^)\s>]+)")]
    private static partial Regex ImageRef();

    [GeneratedRegex(@"\{loc:Str\s+([\w.]+)\s*\}")]
    private static partial Regex XamlKey();

    [GeneratedRegex(@"\b(?:Str\.(?:Get|Format)|ConfigDisplayName)\(\s*""([\w.]+)""")]
    private static partial Regex CodeKey();

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XmlComment();

    [GeneratedRegex(@"//.*$", RegexOptions.Multiline)]
    private static partial Regex LineComment();

    [GeneratedRegex(@"^(`{3,}|~{3,})")]
    private static partial Regex FenceRun();

    [GeneratedRegex(@"`[^`]*`")]
    private static partial Regex InlineCode();
}
