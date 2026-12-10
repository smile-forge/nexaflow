using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Nexaflow.Features.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Architecture;

/// <summary>
/// Each UI journey suite against everything it must cover (<see cref="JourneySuiteLedger"/>): what a journey covers is named by
/// <c>[JourneyCovers]</c>, and what none covers yet is listed in the suite's <c>still-to-cover.txt</c>, a list that only shrinks.
/// The items come from where they are defined — the viewers from the bundled filemap, the settings from every feature's config,
/// and the shell's areas, each feature's behaviours and its AI tools from the live product tree, which is gitignored: those hold
/// where the tree is (a developer's checkout, or a worktree of it), and say nothing in CI. The pages a user opens without a file
/// are the feature manager's to name, so their keys are held in Tests.Core (<c>JourneySuitePageCoverageTests</c>).
/// </summary>
[TestClass]
[NoCoverage("architecture guard")]
public class JourneySuiteCoverageTests
{
    private static readonly string Root = RepoRoot.Locate();

    private static readonly string FileMap =
        Path.Combine(Root, "src", "Nexaflow.Features", "Nexaflow.Features.WindowsFileSystem", "FileActions", "default-filemap.json");

    [TestMethod]
    public void Every_viewer_is_opened_by_the_mouse_journeys_or_still_to_cover() => AssertLedger(JourneySuite.Mouse, "viewer", ViewerKeys());

    [TestMethod]
    public void Every_viewer_is_opened_by_the_keyboard_journeys_or_still_to_cover() => AssertLedger(JourneySuite.Keyboard, "viewer", ViewerKeys());

    [TestMethod]
    public void Every_shell_area_is_used_by_the_mouse_journeys_or_still_to_cover() => AssertFromTree(JourneySuite.Mouse, "shell", ShellKeys);

    [TestMethod]
    public void Every_shell_area_is_used_by_the_keyboard_journeys_or_still_to_cover() => AssertFromTree(JourneySuite.Keyboard, "shell", ShellKeys);

    [TestMethod]
    public void Every_behaviour_is_exercised_by_the_ux_journeys_or_still_to_cover() => AssertFromTree(JourneySuite.Ux, "node", BehaviourKeys);

    [TestMethod]
    public void Every_setting_is_checked_by_the_ux_journeys_or_still_to_cover() => AssertLedger(JourneySuite.Ux, "config", SettingKeys());

    [TestMethod]
    public void Every_ai_tool_is_used_by_a_local_model_in_the_ai_journeys_or_still_to_cover() => AssertFromTree(JourneySuite.Ai, "ai", AiToolKeys);

    [TestMethod]
    public void What_is_left_to_unit_tests_names_the_test_proving_it()
    {
        var unnamed = JourneySuiteLedger.UnitTestEntriesNamingNoTest();
        Assert.AreEqual(0, unnamed.Count,
            "An item left to unit tests names, after it on its line, the test that proves it whole:\n  " + string.Join("\n  ", unnamed));
    }

    [TestMethod]
    public void The_sources_name_items_of_every_kind()
    {
        Assert.IsTrue(ViewerKeys().Count > 50, "the filemap's viewers were not read");
        Assert.IsTrue(SettingKeys().Count > 20, "the features' settings were not read");
    }

    private static void AssertFromTree(JourneySuite suite, string kind, Func<LiveProductTree, IReadOnlySet<string>> keys)
    {
        if (LiveProductTree.TryLoad() is not { } tree) return;   // the tree is gitignored: a dev-time guard, as ProductTreeCoverageTests is
        AssertLedger(suite, kind, keys(tree));
    }

    private static void AssertLedger(JourneySuite suite, string kind, IReadOnlySet<string> keys)
    {
        var problems = JourneySuiteLedger.Problems(suite, kind, keys);
        Assert.AreEqual(0, problems.Count, $"The {suite} suite's '{kind}' items:\n  " + string.Join("\n  ", problems));
    }

    // ── Where the items come from ───────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every extension the bundled filemap opens in a viewer by default — the route a double-click or Enter takes.</summary>
    private static IReadOnlySet<string> ViewerKeys()
    {
        using var map = JsonDocument.Parse(File.ReadAllText(FileMap));
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in map.RootElement.EnumerateArray())
        {
            if (rule.GetProperty("ExperienceId").GetString() == "/") continue;   // the fallback: no viewer of its own
            foreach (var criterion in rule.GetProperty("Criteria").EnumerateArray())
                if (criterion.GetProperty("Type").GetString() == "Extension"
                    && criterion.GetProperty("Value").GetString() is { } value && value.StartsWith("*.", StringComparison.Ordinal))
                    keys.Add("viewer:" + value[1..].ToLowerInvariant());
        }
        return keys;
    }

    /// <summary>Each area of the shell: the children of the tree's <c>core-ux</c>.</summary>
    private static IReadOnlySet<string> ShellKeys(LiveProductTree tree)
        => tree.ChildrenOf("core-ux").Select(id => "shell:" + id).ToHashSet(StringComparer.Ordinal);

    /// <summary>What each feature does — its Functionality node's children — and what each area of the shell holds.</summary>
    private static IReadOnlySet<string> BehaviourKeys(LiveProductTree tree)
    {
        var features = tree.ChildrenOf("features")
            .SelectMany(feature => tree.ChildrenOf(feature).Where(child => tree.TitleOf(child) == "Functionality"))
            .SelectMany(tree.ChildrenOf);
        var shell = tree.ChildrenOf("core-ux").SelectMany(tree.ChildrenOf);
        return features.Concat(shell).Select(id => "node:" + id).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Each tool a feature offers a model: the leaves under its <c>…-ai-act</c> node.</summary>
    private static IReadOnlySet<string> AiToolKeys(LiveProductTree tree)
        => tree.ChildrenOf("features")
               .SelectMany(feature => tree.DescendantsOf(feature).Where(id => id.EndsWith("-ai-act", StringComparison.Ordinal)))
               .SelectMany(tree.LeavesUnder)
               .Select(id => "ai:" + id)
               .ToHashSet(StringComparer.Ordinal);

    /// <summary>Every setting a feature saves: each public, settable property its configs declare and write to disk.</summary>
    private static IReadOnlySet<string> SettingKeys()
        => Directory.GetFiles(AppContext.BaseDirectory, "Nexaflow.Features.*.dll")
                    .Select(path => Assembly.Load(Path.GetFileNameWithoutExtension(path)))
                    .SelectMany(TypesOf)
                    .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(IFeatureConfig).IsAssignableFrom(type))
                    .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                        .Where(p => p.GetMethod is { IsPublic: true } && p.SetMethod is { IsPublic: true }
                                    && !p.IsDefined(typeof(JsonIgnoreAttribute))
                                    && p.Name is not (nameof(IFeatureConfig.ConfigName) or "FriendlyName"))
                        .Select(p => $"config:{type.Name}.{p.Name}"))
                    .ToHashSet(StringComparer.Ordinal);

    private static IEnumerable<Type> TypesOf(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException partial) { return partial.Types.OfType<Type>(); }
    }
}
