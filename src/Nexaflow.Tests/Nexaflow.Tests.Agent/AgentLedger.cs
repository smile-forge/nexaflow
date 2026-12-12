using System.Reflection;

using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// What an agent test covers: one key of the kind <c>kind:name</c> — <c>tool:Json/read_json</c>, <c>context:Json</c>,
/// <c>action:Json/Json_Format</c>. A test says which keys it proves, as <see cref="JourneyCoversAttribute"/> does for a journey, and
/// <see cref="AgentLedger"/> holds those against every key the code makes (<see cref="AgentCoverageKeys"/>).
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
internal sealed class AgentCoversAttribute(string key) : Attribute
{
    /// <summary>The item covered, as <c>kind:name</c>.</summary>
    public string Key { get; } = key;
}

/// <summary>
/// What the agent tests cover, held against every key the code makes: a ratchet, as the journey suites' are. A key no test covers
/// is listed in a ledger file of <c>AgentPages\</c> and the list only shrinks — a new page, tool or action no test covers fails until
/// a test covers it or it is listed, and a listed key that a test now covers, or that names nothing, fails until it is taken off.
/// </summary>
internal static class AgentLedger
{
    /// <summary>The agent suite's project folder, where the ledger files are.</summary>
    public static string Folder => Path.Combine(TestSampleData.RepoRoot, "src", "Nexaflow.Tests", "Nexaflow.Tests.Agent");

    /// <summary>The pages, contexts and tools no agent test covers yet: one key a line.</summary>
    public static string StillToCoverFile => Path.Combine(Folder, "still-to-cover.txt");

    /// <summary>
    /// The user actions that have no tool: one <c>action:</c> key a line, then <c>gap</c> (it should have one, and why), <c>no-tool:</c> and why
    /// it should have none, or <c>unreviewed</c> (nobody has decided yet — the entries a feature's pass takes up).
    /// </summary>
    public static string ActionsWithoutToolFile => Path.Combine(Folder, "actions-without-a-tool.txt");

    /// <summary>Every key a test of this assembly says it covers, with the method that says so.</summary>
    public static IReadOnlyList<(string Key, MethodInfo Test)> Declared() =>
    [
        .. typeof(AgentLedger).Assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .SelectMany(method => method.GetCustomAttributes<AgentCoversAttribute>().Select(cover => (cover.Key, method)))
    ];

    /// <summary>The covers declared on something that is not a test, which nothing runs.</summary>
    public static IReadOnlyList<string> CoversNothingRuns() =>
    [
        .. Declared().Where(declared => declared.Test.GetCustomAttribute<TestMethodAttribute>() is null)
                     .Select(declared => $"{declared.Key} — declared on {declared.Test.DeclaringType?.Name}.{declared.Test.Name}, which is not a test")
    ];

    /// <summary>
    /// What is wrong with <paramref name="ledger"/> for the keys of <paramref name="kinds"/>, given <paramref name="keys"/>, every key
    /// of those kinds there is, and <paramref name="alsoCovered"/>, what is covered without a test saying so — empty when every key is
    /// covered or listed, nothing listed is covered, and everything named exists.
    /// </summary>
    public static IReadOnlyList<string> Problems(string ledger, IReadOnlySet<string> keys, IReadOnlySet<string> alsoCovered, params string[] kinds)
    {
        bool OfKind(string key) => kinds.Any(kind => key.StartsWith(kind + ":", StringComparison.Ordinal));

        var covered  = Declared().Select(declared => declared.Key).Concat(alsoCovered).Where(OfKind).ToHashSet(StringComparer.Ordinal);
        var listed   = Entries(ledger).Select(entry => entry.Key).Where(OfKind).ToHashSet(StringComparer.Ordinal);
        var name     = Path.GetFileName(ledger);
        var problems = new List<string>();

        foreach (var key in keys.Where(OfKind).Order(StringComparer.Ordinal))
            if (!covered.Contains(key) && !listed.Contains(key))
                problems.Add($"{key} — no agent test covers it and {name} does not list it: cover it, or list it");
        foreach (var key in listed.Order(StringComparer.Ordinal))
        {
            if (covered.Contains(key)) problems.Add($"{key} — covered now: take it off {name}");
            else if (!keys.Contains(key)) problems.Add($"{key} — names nothing that exists: take it off {name}");
        }
        foreach (var key in covered.Order(StringComparer.Ordinal))
            if (!keys.Contains(key) && !listed.Contains(key))
                problems.Add($"{key} — an agent test says it covers this, and nothing of that name exists");
        return problems;
    }

    /// <summary>The entries of <c>actions-without-a-tool.txt</c> that say none of <c>gap</c>, <c>no-tool:</c> with a reason, or <c>unreviewed</c>.</summary>
    public static IReadOnlyList<string> ActionEntriesWithoutAReason() =>
    [
        .. Entries(ActionsWithoutToolFile)
            .Where(entry => !(entry.Note == "unreviewed"
                                          || entry.Note.StartsWith("gap", StringComparison.Ordinal)
                                          || (entry.Note.StartsWith("no-tool:", StringComparison.Ordinal) && entry.Note.Length > "no-tool:".Length + 3)))
            .Select(entry => entry.Key)
    ];

    /// <summary>
    /// The AI suite's <c>ai:</c> keys an agent test proves: a tool's node, titled with the name of a tool an agent test covers and offered
    /// by an assembly of the feature the node is under; and a facet of a tool, which an agent test proving it names itself
    /// (<c>[AgentCovers("ai:&lt;leaf&gt;")]</c>), since covering the tool need not exercise the facet. Proved here, it needs no AI journey.
    /// </summary>
    public static IReadOnlySet<string> AiActKeysProved(IEnumerable<AiActLeaf> leaves, AgentToolInventory offered)
    {
        var declared = Declared().Select(cover => cover.Key).ToHashSet(StringComparer.Ordinal);
        var proved   = declared.Where(offered.ToolAssemblies.ContainsKey)
                               .Select(key => (Assembly: offered.ToolAssemblies[key], Tool: key[(key.LastIndexOf('/') + 1)..]))
                               .ToHashSet();
        return leaves.Where(leaf => leaf.Assemblies.Any(assembly => proved.Contains((assembly, leaf.Title))))
                     .Select(leaf => leaf.Key)
                     .Concat(declared.Where(key => key.StartsWith("ai:", StringComparison.Ordinal)))
                     .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>A ledger's entries: a key, then anything after it on the line; blank lines and <c>#</c> comments skipped.</summary>
    private static IEnumerable<(string Key, string Note)> Entries(string path)
    {
        if (!File.Exists(path)) yield break;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var split = line.IndexOfAny([' ', '\t']);
            yield return split < 0 ? (line, "") : (line[..split], line[split..].Trim());
        }
    }
}
