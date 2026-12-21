using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Nexaflow.Shell;
using Nexaflow.Shell.Controls;

using Nexaflow.Shell.Services;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

[TestClass]
[NoCoverage("feature discovery / live config-view plumbing — no single product node")]
public class FeatureCatalogTests
{
    // ── The regression that broke the action bar + git viewlet ─────────────────
    // Feature configs register only when their assembly is lazily activated, which can happen AFTER the
    // config view was handed to a registry (e.g. while it discovers actions across features). A snapshot
    // would miss those; the live view must see them.
    [TestMethod]
    public void LiveFeatureConfigView_SeesConfigsRegisteredAfterCreation()
    {
        var global = new Dictionary<Type, IFeatureConfig>();
        var view   = new LiveFeatureConfigView(global, workspace: null);

        Assert.IsFalse(view.ContainsKey(typeof(SampleConfig)), "config not registered yet");

        // Simulate an assembly activating and registering its global config after the view was built.
        global[typeof(SampleConfig)] = new SampleConfig();

        Assert.IsTrue(view.ContainsKey(typeof(SampleConfig)), "live view must reflect later registrations");
        Assert.IsTrue(view.TryGetValue(typeof(SampleConfig), out var cfg) && cfg is SampleConfig);
    }

    // ── Discovery resolves types across feature assemblies (loading them on demand) ──
    [TestMethod]
    public void FeatureCatalog_ResolvesFolderViewletsIncludingGit()
    {
        var catalog = TestRuntimes.NewCatalog();
        catalog.Initialize((_, _) => { });   // no-op activation: isolate discovery/resolution

        var viewlets = catalog.TypesImplementing<IFolderViewlet>();

        Assert.IsTrue(viewlets.Count > 0, "expected folder viewlets to be discovered");
        Assert.IsTrue(
            viewlets.Any(t => t.FullName == "Nexaflow.Features.Git.Viewlets.GitViewlet"),
            "the Git folder viewlet must be resolvable from a different (lazily loaded) assembly");
    }

    [TestMethod]
    public void FeatureCatalog_ResolvesFileActions()
    {
        var catalog = TestRuntimes.NewCatalog();
        catalog.Initialize((_, _) => { });

        Assert.IsTrue(catalog.TypesImplementing<IFileAction>().Count > 0,
            "file actions must be discoverable so the action bar can populate");
    }

    // ── The index is what the file system builds a selection's actions from, before it loads any ──
    [TestMethod]
    public void EveryFileAction_IsIndexedWithTheExperienceItDeclares()
    {
        var catalog = TestRuntimes.NewCatalog();
        catalog.Initialize((_, _) => { });

        var indexed = catalog.EntriesImplementing(typeof(IFileAction));
        Assert.IsTrue(indexed.Count > 0);
        foreach (var (file, entry) in indexed)
        {
            var type     = catalog.ResolveType(file, entry.Name);
            var declared = type?.GetProperty("StaticExperienceId", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                               ?.GetValue(null) as string;
            Assert.AreEqual(declared, entry.ExperienceId, $"{entry.Name}'s experience, as the index read it");
        }
    }

    [TestMethod]
    public void TheLazyDiscovery_NamesWhatTheEagerOneResolves()
    {
        var catalog = TestRuntimes.NewCatalog();
        catalog.Initialize((_, _) => { });

        var named = new CatalogTypes(catalog).Implementing<IFolderViewlet>();

        CollectionAssert.AreEquivalent(catalog.TypesImplementing<IFolderViewlet>().Select(type => type.FullName).ToList(),
                                       named.Select(type => type.TypeName).ToList());
        Assert.IsTrue(named.All(type => type.Implements(typeof(IFolderViewlet)) && type.Resolve() is { } resolved
                                        && typeof(IFolderViewlet).IsAssignableFrom(resolved)));
    }

    // ── The shell's own assemblies are catalogued beside the features ──
    // The app, the session and the assistant are named like no feature, yet each carries what the catalogue must find: the app
    // its page kinds and the views of the session's configs, the session its configs. Missed, Options draws no Shell or About
    // page and Help is an empty tab.
    [TestMethod]
    public void TheShellsOwnAssemblies_AreIndexedAndActivated_BesideTheFeatures()
    {
        var catalog   = TestRuntimes.NewCatalog();
        var activated = new List<Assembly>();
        catalog.Initialize((assembly, _) => activated.Add(assembly));

        Assert.AreEqual(typeof(AiPersonaControl), catalog.ViewTypeFor(typeof(AiPersonaConfig)),
            "the app's views of the session's configs are indexed");
        CollectionAssert.IsSubsetOf(
            new[] { typeof(AiPersonaControl).Assembly, typeof(ShellConfig).Assembly, typeof(AIService).Assembly }, activated,
            "the app, the session and the assistant are activated as the catalogue starts");
    }

    private sealed class SampleConfig : IFeatureConfig
    {
        public string ConfigName  => "sample-test";
        public string FriendlyName => "Sample";
    }
}
