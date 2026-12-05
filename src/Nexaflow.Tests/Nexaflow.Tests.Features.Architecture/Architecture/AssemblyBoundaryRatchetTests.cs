using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Architecture;

/// <summary>
/// An assembly's internals are its own. A production assembly that hands them to another with <c>InternalsVisibleTo</c> has no
/// boundary with it: the other reaches whatever it likes, and a second toolkit's surface or a second host would have to be granted the
/// same to work at all. Only test assemblies may be let in. Both rules here are ratchets, like <see cref="CoreSingletonRatchetTests"/>:
/// what is still to be removed is listed, a new one fails, and a listed one that is gone fails until its line is deleted.
/// </summary>
[TestClass]
[NoCoverage("whole-repo architecture guard; maps to no single product node")]
public class AssemblyBoundaryRatchetTests
{
    private static readonly string Root = RepoRoot.Locate();

    private static string Listed(string name) =>
        Path.Combine(Root, "src", "Nexaflow.Tests", "Nexaflow.Tests.Features.Architecture", "Architecture", name);

    // ── InternalsVisibleTo between production assemblies ───────────────────────

    /// <summary><c>&lt;InternalsVisibleTo Include="…"/&gt;</c> in a project file.</summary>
    private static readonly Regex ProjectFriend = new(@"<InternalsVisibleTo\s+Include=""([^""]+)""", RegexOptions.Compiled);

    /// <summary><c>[assembly: InternalsVisibleTo("…")]</c> in source.</summary>
    private static readonly Regex SourceFriend = new(@"\[\s*assembly\s*:\s*(?:System\.Runtime\.CompilerServices\.)?InternalsVisibleTo\s*\(\s*""([^"",]+)",
                                                     RegexOptions.Compiled);

    [TestMethod]
    [TestCategory("Unit")]
    public void No_production_assembly_lets_another_into_its_internals()
    {
        var fresh = ProductionFriends().Except(Baseline("production-friends.txt")).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(0, fresh.Count,
            $"{fresh.Count} production assembly(ies) let another production assembly into their internals:\n  "
          + string.Join("\n  ", fresh)
          + "\nWhat another assembly needs is the owner's public contract, designed for it; only test assemblies may see internals.");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void The_friends_baseline_has_no_stale_entries()
    {
        var found = ProductionFriends().ToHashSet(StringComparer.Ordinal);
        var gone = Baseline("production-friends.txt").Where(entry => !found.Contains(entry)).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(0, gone.Count,
            "production-friends.txt is out of date — these are gone; delete the lines:\n  " + string.Join("\n  ", gone));
    }

    /// <summary>Every <c>owner -&gt; friend</c> pair between two production assemblies under <c>src/</c>, <c>external/</c> aside.</summary>
    private static IEnumerable<string> ProductionFriends()
    {
        var src = Path.Combine(Root, "src");
        foreach (var project in Directory.EnumerateFiles(src, "*.csproj", SearchOption.AllDirectories))
        {
            var owner = Path.GetFileNameWithoutExtension(project);
            if (IsTest(owner) || CodeWithoutComments.IsBuildOutput(project)) continue;

            var folder = Path.GetDirectoryName(project)!;
            var friends = ProjectFriend.Matches(File.ReadAllText(project)).Select(m => m.Groups[1].Value)
                .Concat(Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
                                 .Where(file => !CodeWithoutComments.IsBuildOutput(file))
                                 .SelectMany(file => SourceFriend.Matches(CodeWithoutComments.Read(file)).Select(m => m.Groups[1].Value)));

            foreach (var friend in friends.Select(f => f.Trim()).Where(f => !IsTest(f)).Distinct(StringComparer.Ordinal))
                yield return $"{owner} -> {friend}";
        }
    }

    private static bool IsTest(string assembly) =>
        assembly.StartsWith("Nexaflow.Tests", StringComparison.Ordinal) || assembly == "DynamicProxyGenAssembly2";

    // ── Who makes a ContentEngine ─────────────────────────────────────────────

    /// <summary>
    /// A <c>ContentEngine</c> is the text control's own: it makes one and keeps it, and a page talks to the control, never to an engine.
    /// Content read or laid where nothing shows it goes through the engine's off-screen service. These are the only files that may make
    /// one, repo-relative.
    /// </summary>
    private static readonly string[] EngineMakers =
    [
        "src/Nexaflow.Visuals.Text/Surface/NexaTextSurface.cs",
        // The same text control on Avalonia: a second painter over the same engine, which makes and keeps its own as the WPF one does.
        "src/Nexaflow.Visuals.Avalonia.Text/Surface/NexaTextSurface.cs",
        "src/Nexaflow.Markdown/Engine/OffScreen.cs",
    ];

    /// <summary><c>new ContentEngine(</c>, or a <c>ContentEngine</c> field or variable made with a target-typed <c>new(</c>.</summary>
    private static readonly Regex MakesEngine = new(@"\bnew\s+ContentEngine\s*\(|\bContentEngine\??\s+\w+\s*=\s*new\s*\(", RegexOptions.Compiled);

    [TestMethod]
    [TestCategory("Unit")]
    public void Only_the_text_control_and_the_off_screen_service_make_a_ContentEngine()
    {
        var fresh = EngineMakingFiles().Except(EngineMakers).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(0, fresh.Count,
            $"{fresh.Count} file(s) make a ContentEngine:\n  " + string.Join("\n  ", fresh)
          + "\nShow content with the text control, which makes and keeps its own engine; read or lay it off screen with the off-screen service.");
    }

    /// <summary>Every production file under <c>src/</c> that makes a <c>ContentEngine</c>, repo-relative.</summary>
    private static IEnumerable<string> EngineMakingFiles() =>
        Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(file => !CodeWithoutComments.IsBuildOutput(file))
            .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
            .Where(file => !file.StartsWith("src/Nexaflow.Tests/", StringComparison.Ordinal))
            .Where(file => MakesEngine.IsMatch(CodeWithoutComments.Read(Path.Combine(Root, file))));

    // ── What the rendering assemblies reach ───────────────────────────────────

    /// <summary>
    /// A <c>Nexaflow.Visuals.*</c> assembly renders: it draws what it is handed and maps input. Reading files, the locations they live on
    /// and the formats they are written in is <c>Nexaflow.IO.*</c>'s, and what a page does is a feature's — so a rendering assembly reaches
    /// neither, and a page hands its surface what IO read through a contract the surface's engine defines (<c>IContentPictures</c>). A
    /// reference named in the project file counts, and so does one the built assembly uses through another.
    /// </summary>
    [TestMethod]
    [TestCategory("Unit")]
    public void No_rendering_assembly_reaches_IO_or_a_feature()
    {
        var fresh = RenderingReaches().Except(Baseline("rendering-reaching-io.txt")).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(0, fresh.Count,
            $"{fresh.Count} rendering assembly(ies) reach loading or a page's flow:\n  " + string.Join("\n  ", fresh)
          + "\nThe surface defines what it needs as a contract in its engine; the feature that shows it reads through IO and hands it over.");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void The_rendering_baseline_has_no_stale_entries()
    {
        var found = RenderingReaches().ToHashSet(StringComparer.Ordinal);
        var gone = Baseline("rendering-reaching-io.txt").Where(entry => !found.Contains(entry)).Order(StringComparer.Ordinal).ToList();

        Assert.AreEqual(0, gone.Count,
            "rendering-reaching-io.txt is out of date — these are gone; delete the lines:\n  " + string.Join("\n  ", gone));
    }

    /// <summary>The project a <c>&lt;ProjectReference Include="…"/&gt;</c> names, by its file name.</summary>
    private static readonly Regex NamedProject = new(@"<ProjectReference\s+Include=""(?:[^""]*[\\/])?([^""\\/]+)\.csproj""", RegexOptions.Compiled);

    private static bool LoadsOrFlows(string assembly) =>
        assembly.StartsWith("Nexaflow.IO.", StringComparison.Ordinal) || assembly.StartsWith("Nexaflow.Features.", StringComparison.Ordinal);

    /// <summary>Every <c>rendering -&gt; IO or feature</c> pair: named by a Visuals project, or used by its built assembly.</summary>
    private static IEnumerable<string> RenderingReaches()
    {
        foreach (var project in Directory.EnumerateFiles(Path.Combine(Root, "src"), "Nexaflow.Visuals.*.csproj", SearchOption.AllDirectories))
        {
            if (CodeWithoutComments.IsBuildOutput(project)) continue;

            var owner = Path.GetFileNameWithoutExtension(project);
            var named = NamedProject.Matches(CodeWithoutComments.Read(project)).Select(m => m.Groups[1].Value);
            var used = File.Exists(Path.Combine(AppContext.BaseDirectory, owner + ".dll"))
                ? Assembly.Load(owner).GetReferencedAssemblies().Select(reference => reference.Name!)
                : [];

            foreach (var reached in named.Concat(used).Where(LoadsOrFlows).Distinct(StringComparer.Ordinal))
                yield return $"{owner} -> {reached}";
        }
    }

    private static HashSet<string> Baseline(string name)
    {
        var file = Listed(name);
        if (!File.Exists(file)) return new HashSet<string>(StringComparer.Ordinal);
        return File.ReadAllLines(file)
                   .Select(line => line.Trim())
                   .Where(line => line.Length > 0 && !line.StartsWith("#", StringComparison.Ordinal))
                   .ToHashSet(StringComparer.Ordinal);
    }
}
