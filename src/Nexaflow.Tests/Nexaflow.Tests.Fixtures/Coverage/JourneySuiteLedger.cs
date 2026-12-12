using System.Text.RegularExpressions;

namespace Nexaflow.Tests.Fixtures;

/// <summary>The four UI journey suites, each a folder of <c>Nexaflow.Tests.UIJourneys</c> named as the member is.</summary>
public enum JourneySuite
{
    /// <summary>A user of the mouse and their eyes: no view they open, and nothing the shell offers, ends in a crash.</summary>
    Mouse,

    /// <summary>A user of the keyboard alone: the same, without the mouse.</summary>
    Keyboard,

    /// <summary>What each feature offers can be done through its UI, and does what it says: content made is checked, and a setting
    /// changed changes what it governs. What a unit test already proves whole is left to it.</summary>
    Ux,

    /// <summary>What each feature offers a model, a local model can do — or, for a tool, an agent test proves (<c>Nexaflow.Tests.Agent</c>).</summary>
    Ai,
}

/// <summary>
/// What a journey suite covers, held against every item it must: a ratchet, as <c>automation-ids-without-a-journey.txt</c> is. Each
/// item is a key, <c>kind:name</c>. A journey names the keys it covers with <see cref="JourneyCoversAttribute"/>; a key none covers
/// is listed in the suite's <c>still-to-cover.txt</c>, and the list only shrinks — a new item no journey covers fails until a
/// journey covers it or it is listed, and a listed key that is covered, or names nothing, fails until it is taken off. The UX suite
/// also has <c>left-to-unit-tests.txt</c>: an item a unit test proves whole, each naming that test, counts as covered there.
/// </summary>
public static class JourneySuiteLedger
{
    private static readonly Regex Declared = new(@"JourneyCovers\(\s*""([^""]+)""\s*\)", RegexOptions.Compiled);

    /// <summary>
    /// What a sweep of the sample corpus covers, named once: the extension of every sample file a double-click shows in the app — in a
    /// viewer of its own or browsed in place (<see cref="BundledFileMap"/>) — the files such a sweep opens one by one.
    /// </summary>
    public const string SampledViewers = "viewer:sampled";

    /// <summary>The viewer keys <see cref="SampledViewers"/> stands for.</summary>
    public static IReadOnlySet<string> SampledViewerKeys() =>
        TestSampleData.SetNames
            .SelectMany(TestSampleData.FileNames)
            .Where(name => BundledFileMap.OutcomeOf(name) is DoubleClickOutcome.OpensIn or DoubleClickOutcome.BrowsedInPlace)
            .Select(name => "viewer:" + BundledFileMap.ExtensionOf(name))
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>The suite's folder in the journey project.</summary>
    public static string Folder(JourneySuite suite)
        => Path.Combine(TestSampleData.RepoRoot, "src", "Nexaflow.Tests", "Nexaflow.Tests.UIJourneys", suite.ToString());

    /// <summary>The suite's list of what it does not cover yet.</summary>
    public static string StillToCoverFile(JourneySuite suite) => Path.Combine(Folder(suite), "still-to-cover.txt");

    /// <summary>The UX suite's list of what a unit test proves whole, each with the test that does.</summary>
    public static string LeftToUnitTestsFile => Path.Combine(Folder(JourneySuite.Ux), "left-to-unit-tests.txt");

    /// <summary>
    /// What is wrong with the suite's ledger for every key of <paramref name="kind"/>, given <paramref name="keys"/>, every item of
    /// that kind there is, and <paramref name="alsoCovered"/>, what is covered by a test outside the suite — empty when every key is
    /// covered or listed, nothing listed is covered, and everything named exists.
    /// </summary>
    public static IReadOnlyList<string> Problems(JourneySuite suite, string kind, IReadOnlySet<string> keys, IReadOnlySet<string>? alsoCovered = null)
    {
        var prefix   = kind + ":";
        var covered  = Covered(suite).Concat(alsoCovered ?? new HashSet<string>())
                                     .Where(key => key.StartsWith(prefix, StringComparison.Ordinal))
                                     .ToHashSet(StringComparer.Ordinal);
        var listed   = Entries(StillToCoverFile(suite)).Select(entry => entry.Key)
                                                       .Where(key => key.StartsWith(prefix, StringComparison.Ordinal))
                                                       .ToHashSet(StringComparer.Ordinal);
        var coverer  = alsoCovered is null ? $"{suite} journey" : $"{suite} journey or other test";
        var problems = new List<string>();

        foreach (var key in keys.Order(StringComparer.Ordinal))
            if (!covered.Contains(key) && !listed.Contains(key))
                problems.Add($"{key} — no {coverer} covers it and {Name(StillToCoverFile(suite))} does not list it: cover it, or list it");
        foreach (var key in listed.Order(StringComparer.Ordinal))
        {
            if (covered.Contains(key)) problems.Add($"{key} — covered now: take it off {Name(StillToCoverFile(suite))}");
            else if (!keys.Contains(key)) problems.Add($"{key} — names nothing that exists: take it off {Name(StillToCoverFile(suite))}");
        }
        foreach (var key in covered.Order(StringComparer.Ordinal))
            if (!keys.Contains(key) && !listed.Contains(key))
                problems.Add($"{key} — a {coverer} says it covers this, and nothing of that name exists");
        return problems;
    }

    /// <summary>The keys the suite's journeys say they cover, and for the UX suite those a unit test proves whole.</summary>
    public static IReadOnlySet<string> Covered(JourneySuite suite)
    {
        var covered = new HashSet<string>(StringComparer.Ordinal);
        if (Directory.Exists(Folder(suite)))
            foreach (var file in Directory.EnumerateFiles(Folder(suite), "*.cs", SearchOption.AllDirectories))
                foreach (Match match in Declared.Matches(File.ReadAllText(file)))
                {
                    if (match.Groups[1].Value == SampledViewers) covered.UnionWith(SampledViewerKeys());
                    else covered.Add(match.Groups[1].Value);
                }
        if (suite == JourneySuite.Ux)
            foreach (var entry in Entries(LeftToUnitTestsFile))
                covered.Add(entry.Key);
        return covered;
    }

    /// <summary>
    /// Each tool a feature offers a model, as the product tree names it: every leaf under a feature's <c>…-ai-act</c> node, the AI suite's
    /// <c>ai:</c> keys, with its title and the assemblies the feature's node links. A tool's node is titled with the tool's name; a leaf
    /// beneath one is a facet of that tool, titled for what it does.
    /// </summary>
    public static IReadOnlyList<AiActLeaf> AiActLeaves(LiveProductTree tree) =>
    [
        .. tree.ChildrenOf("features")
               .SelectMany(feature => tree.DescendantsOf(feature)
                                          .Where(id => id.EndsWith("-ai-act", StringComparison.Ordinal))
                                          .SelectMany(tree.LeavesUnder)
                                          .Select(leaf => new AiActLeaf("ai:" + leaf, tree.AssembliesOf(feature), tree.TitleOf(leaf))))
               .DistinctBy(leaf => leaf.Key)
    ];

    /// <summary>The entries of <c>left-to-unit-tests.txt</c> that do not name the unit test proving them.</summary>
    public static IReadOnlyList<string> UnitTestEntriesNamingNoTest()
        => [.. Entries(LeftToUnitTestsFile).Where(entry => entry.Note.Length == 0).Select(entry => entry.Key)];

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

    private static string Name(string path) => $"{Path.GetFileName(Path.GetDirectoryName(path))}/{Path.GetFileName(path)}";
}

/// <summary>
/// A tool a feature offers a model, as the product tree names it (<see cref="JourneySuiteLedger.AiActLeaves"/>): its <c>ai:</c> key, the
/// assemblies of the feature that offers it, and its title — the tool's name, for a tool's own node.
/// </summary>
public sealed record AiActLeaf(string Key, IReadOnlyList<string> Assemblies, string Title);
