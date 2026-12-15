using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Architecture;

/// <summary>
/// Mechanical enforcement of the layering "Hard Rules" (CLAUDE.md). Nothing in MSBuild stops a
/// feature from referencing Core or a sibling feature, and nothing stops a stray
/// <c>Application.Current.Dispatcher</c> — until these tests, the rules held purely by discipline.
/// A violation is now a red build instead of a review catch.
/// </summary>
[TestClass]
[NoCoverage("architecture guard")]
public class ArchitectureRulesTests
{
    /// <summary>Every feature assembly deployed next to the test exe — this project references all
    /// of them, so a feature missing here is itself a failure (see <see cref="FeatureTouchPointTests"/>).</summary>
    private static IReadOnlyList<Assembly> FeatureAssemblies()
        => Directory.GetFiles(AppContext.BaseDirectory, "Nexaflow.Features.*.dll")
                    .Select(p => Assembly.Load(Path.GetFileNameWithoutExtension(p)))
                    .ToList();

    /// <summary>
    /// The app, by its own type: what it is called on disk (Nexaflow) is a packaging choice that has changed before, and a rule that
    /// names it by its file name stops checking anything the day it does.
    /// </summary>
    private static readonly Assembly[] Apps = [typeof(Nexaflow.Shell.App).Assembly];

    [TestMethod]
    public void Features_never_reference_an_app()
    {
        var apps = Apps.Select(app => app.GetName().Name).ToHashSet(StringComparer.Ordinal);
        var offenders = FeatureAssemblies()
            .SelectMany(feature => feature.GetReferencedAssemblies()
                .Where(reference => apps.Contains(reference.Name!))
                .Select(reference => $"{feature.GetName().Name} -> {reference.Name}"))
            .ToList();

        Assert.AreEqual(0, offenders.Count,
            "Features depend only on Features.Common + the shared Visuals.*/IO.* libs, never an app. " +
            $"Offenders: {string.Join(", ", offenders)}");
    }

    [TestMethod]
    public void Apps_never_use_a_feature()
    {
        // An app lists the features it ships (Nexaflow.Plugins.Deploy.targets) and compiles against none: each lands beside it,
        // where the catalog finds it. The compiler records a reference only to an assembly whose types the code names, so one here
        // means the app reached past the catalog into a feature — which the publish, the installer's payload check, lazy loading and
        // an app built for one OS shipping only that OS's features all assume it never does.
        var offenders = Apps
            .SelectMany(app => app.GetReferencedAssemblies()
                .Where(reference => reference.Name!.StartsWith("Nexaflow.Features.", StringComparison.Ordinal)
                                    && reference.Name != "Nexaflow.Features.Common")
                .Select(reference => $"{app.GetName().Name} -> {reference.Name}"))
            .ToList();

        Assert.AreEqual(0, offenders.Count,
            "An app reaches a feature only through the catalog (FeatureManager, IPageRegistration, [ViewFor]); its reference to " +
            $"one is for shipping it. Offenders: {string.Join(", ", offenders)}");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void Features_Common_references_no_UI_toolkit()
    {
        // Every contract hands out a model, never a control, so another toolkit can draw the same features.
        string[] toolkit = ["PresentationCore", "PresentationFramework", "WindowsBase", "System.Xaml"];
        var referenced = typeof(Nexaflow.Features.Common.Page).Assembly.GetReferencedAssemblies()
            .Select(name => name.Name)
            .Where(name => toolkit.Contains(name))
            .ToList();

        Assert.AreEqual(0, referenced.Count,
            "Features.Common names no UI toolkit: a contract returns a model, drawn by a [ViewFor] view. " +
            $"Referenced: {string.Join(", ", referenced)}");
    }

    [TestMethod]
    public void Features_never_reference_another_feature()
    {
        var offenders = new List<string>();
        foreach (var asm in FeatureAssemblies())
        {
            var name = asm.GetName().Name!;
            foreach (var r in asm.GetReferencedAssemblies())
                if (r.Name!.StartsWith("Nexaflow.Features.", StringComparison.Ordinal) &&
                    r.Name != "Nexaflow.Features.Common")
                    offenders.Add($"{name} → {r.Name}");
        }

        Assert.AreEqual(0, offenders.Count,
            "Features may reference only Features.Common (contracts), never each other. " +
            $"Offenders: {string.Join(", ", offenders)}");
    }

    /// <summary>
    /// A feature's view-models, models, services and registrations marshal through <c>IShellServices</c> — <c>RunOnUiAsync</c>,
    /// <c>CreateUiTimer</c> / <c>CreateUiDelay</c>, <c>WatchFile</c> — so they name no UI toolkit, are tested without a UI thread, and
    /// leave timers and watches to the shell, which ends them with the workspace. A feature's Avalonia UI code — its views, controls
    /// and behaviours, under <c>Views/</c>, <c>Controls/</c> or <c>Behaviors/</c> — is toolkit code already, and may post to Avalonia's
    /// dispatcher with the priority it means ("after layout") rather than guess at timing by waiting for a frame. WPF's singletons stay
    /// banned everywhere: a WPF view has its own inherited <c>this.Dispatcher</c>, which does not match these tokens.
    /// </summary>
    [TestMethod]
    public void Features_reach_the_UI_dispatcher_only_from_their_views()
    {
        string[] bannedEverywhere = ["Application.Current.Dispatcher", "Dispatcher.CurrentDispatcher"];
        const string avaloniaDispatcher = "Dispatcher.UIThread";
        var featuresRoot = Path.Combine(RepoRoot.Locate(), "src", "Nexaflow.Features");
        var sep = Path.DirectorySeparatorChar;

        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(featuresRoot, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{sep}obj{sep}") || file.Contains($"{sep}bin{sep}")) continue;
            var relative = Path.GetRelativePath(featuresRoot, file);
            var text = File.ReadAllText(file);

            foreach (var token in bannedEverywhere)
                if (text.Contains(token, StringComparison.Ordinal))
                    offenders.Add($"{relative} ({token})");

            if (text.Contains(avaloniaDispatcher, StringComparison.Ordinal) && !IsFeatureUiCode(relative))
                offenders.Add($"{relative} ({avaloniaDispatcher}, outside Views/, Controls/ or Behaviors/)");
        }

        Assert.AreEqual(0, offenders.Count,
            "A feature reaches the UI thread through IShellServices.RunOnUiAsync / CreateUiTimer / CreateUiDelay / WatchFile; only its "
            + $"Avalonia views, controls and behaviours may use Dispatcher.UIThread. Offenders: {string.Join("; ", offenders)}");
    }

    /// <summary>
    /// Where the dispatcher rule draws its line: a file in a <c>Views</c>, <c>Controls</c> or <c>Behaviors</c> folder of its feature,
    /// at any depth, is UI code; one in the feature's root or any other folder is not — a folder merely named like one deeper in a
    /// path outside the feature does not count, since the path is the feature's own.
    /// </summary>
    [TestMethod]
    [DataRow(@"Nexaflow.Features.Web\Views\HtmlView.axaml.cs", true)]
    [DataRow(@"Nexaflow.Features.WindowsFileSystem\Controls\TokenAutocomplete.cs", true)]
    [DataRow(@"Nexaflow.Features.WindowsFileSystem\Behaviors\MarqueeSelect.cs", true)]
    [DataRow(@"Nexaflow.Features.Network\Views\Graph\DeviceCanvas.cs", true)]
    [DataRow(@"Nexaflow.Features.Web\ViewModels\HtmlViewModel.cs", false)]
    [DataRow(@"Nexaflow.Features.Web\Model\WebAddresses.cs", false)]
    [DataRow(@"Nexaflow.Features.Web\HtmlTabRegistration.cs", false)]
    [DataRow(@"Nexaflow.Features.Web\Services\Views.cs", false)]
    public void The_dispatcher_rule_counts_only_a_features_UI_folders_as_its_views(string relative, bool isUi)
        => Assert.AreEqual(isUi, IsFeatureUiCode(relative.Replace('\\', Path.DirectorySeparatorChar)));

    /// <summary>True for a path, relative to <c>src/Nexaflow.Features</c>, inside its feature's Views, Controls or Behaviors folder.</summary>
    private static bool IsFeatureUiCode(string relativeToFeatures)
    {
        var segments = relativeToFeatures.Split(Path.DirectorySeparatorChar);
        // segments[0] is the feature's project folder, the last is the file: what lies between are the feature's own folders.
        return segments[1..^1].Any(folder => folder is "Views" or "Controls" or "Behaviors");
    }

    /// <summary>
    /// A location backend (<c>Nexaflow.IO.Location.&lt;Kind&gt;</c>) is a leaf over <c>IO.Common</c>, as the codec backends
    /// are: the registry loads it, and nothing of the app's — Core, a feature, the visuals, another backend — is anything it
    /// may know. Its packages (an SSH client, an SMB one) are its own business. A backend joins the check by being referenced
    /// from this project; one in the tree that is not is itself a failure, so the rule cannot narrow by being forgotten, and
    /// with none in the tree it says that nothing was checked rather than passing.
    /// </summary>
    [TestMethod]
    public void Location_backends_reference_only_IO_Common_IO_Native_and_IO_Terminal()
    {
        var inTree = Directory.GetDirectories(Path.Combine(RepoRoot.Locate(), "src"), "Nexaflow.IO.Location.*")
                              .Select(Path.GetFileName)
                              .ToList();
        var backends = Directory.GetFiles(AppContext.BaseDirectory, "Nexaflow.IO.Location.*.dll")
                                .Select(p => Assembly.Load(Path.GetFileNameWithoutExtension(p)))
                                .ToList();

        var unseen = inTree.Except(backends.Select(a => a.GetName().Name)).ToList();
        Assert.AreEqual(0, unseen.Count,
            "Every location backend is referenced from Tests.Features.Architecture, so this rule sees it. " +
            $"Not referenced: {string.Join(", ", unseen)}");

        if (backends.Count == 0)
            Assert.Inconclusive("No Nexaflow.IO.Location.* backend exists yet, so nothing was checked.");

        // IO.Common for the contract; IO.Terminal for a shell on this computer's own ConPTY, which a backend whose host is
        // this PC (WSL) runs its shell in; IO.Native for a backend of one OS (WPD, WSL), which uses its OS's parts directly.
        string[] allowed = ["Nexaflow.IO.Common", "Nexaflow.IO.Native", "Nexaflow.IO.Terminal"];
        var offenders = backends
            .SelectMany(a => a.GetReferencedAssemblies()
                              .Where(r => r.Name!.StartsWith("Nexaflow.", StringComparison.Ordinal) && !allowed.Contains(r.Name))
                              .Select(r => $"{a.GetName().Name} → {r.Name}"))
            .ToList();

        Assert.AreEqual(0, offenders.Count,
            "A location backend references IO.Common, IO.Native, IO.Terminal and its own packages, nothing else of Nexaflow's. " +
            $"Offenders: {string.Join(", ", offenders)}");
    }

    /// <summary>
    /// <c>Nexaflow.IO.Native</c> is this OS's answer to what .NET does not answer, and what is portable reaches it through the
    /// interfaces IO.Common defines, handed in. So only what composes the app (Host, and the app itself), the tests, and a project
    /// that exists for one OS (<see cref="NativeCallsRatchetTests.OneOsProjects"/>) reference it.
    /// </summary>
    [TestMethod]
    public void Only_the_composition_the_tests_and_one_OS_projects_reference_IO_Native()
    {
        string[] composing = ["Nexaflow.Host", "Nexaflow.Shell", "Nexaflow.IO.Native"];
        var offenders = Directory.EnumerateFiles(Path.Combine(RepoRoot.Locate(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(project => !CodeWithoutComments.IsBuildOutput(project))
            .Where(project => CodeWithoutComments.Read(project).Contains(@"Nexaflow.IO.Native\Nexaflow.IO.Native.csproj", StringComparison.OrdinalIgnoreCase))
            .Select(project => Path.GetFileNameWithoutExtension(project))
            .Where(name => !name.StartsWith("Nexaflow.Tests", StringComparison.Ordinal)
                           && !composing.Contains(name, StringComparer.Ordinal)
                           && !NativeCallsRatchetTests.OneOsProjects.Contains(name, StringComparer.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.AreEqual(0, offenders.Count,
            "These reference Nexaflow.IO.Native, which only the composition, the tests and a one-OS project may: "
          + string.Join(", ", offenders)
          + ". Take the IO.Common interface instead, handed in by the host (a feature: by its constructor).");
    }

    /// <summary>
    /// Every page a tab shows is a feature's: an <see cref="Nexaflow.Features.Common.IPageRegistration"/> anywhere but a
    /// <c>Nexaflow.Features.*</c> assembly is a page the shell, a shared library or the session owns, which loads with it rather than when
    /// it is used and reaches past the contracts a feature is held to. Read from every Nexaflow assembly beside the suite — the app's own
    /// among them, so the shell cannot pass for being out of sight — and through base classes, which a search of the source would miss.
    /// </summary>
    [TestMethod]
    public void Tab_registrations_live_only_in_feature_assemblies()
    {
        var looked = Directory.GetFiles(AppContext.BaseDirectory, "Nexaflow*.dll")
                              .Select(path => Path.GetFileNameWithoutExtension(path))
                              .Where(name => !name.StartsWith("Nexaflow.Features.", StringComparison.Ordinal)
                                          && !name.StartsWith("Nexaflow.Tests.", StringComparison.Ordinal))
                              .ToList();

        CollectionAssert.Contains(looked, "Nexaflow", "the app's assembly (Nexaflow.Shell, built as Nexaflow) is beside the suite, so the rule reads the shell too");

        var offenders = looked
            .SelectMany(name => LoadableTypes(Assembly.Load(name))
                .Where(type => type is { IsClass: true, IsAbstract: false } && typeof(Nexaflow.Features.Common.IPageRegistration).IsAssignableFrom(type))
                .Select(type => $"{name}: {type.FullName}"))
            .ToList();

        Assert.AreEqual(0, offenders.Count,
            "A page a tab shows is registered by a feature (Nexaflow.Features.*), never by the shell, the session or a shared library. " +
            $"Offenders: {string.Join(", ", offenders)}");
    }

    /// <summary>The types of <paramref name="assembly"/> that load, where one names something this suite does not carry.</summary>
    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try { return assembly.GetTypes(); }
        catch (ReflectionTypeLoadException partly) { return partly.Types.OfType<Type>(); }
    }
}
