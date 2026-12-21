using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Nexaflow.Syntax.Compiler;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Compiler;

/// <summary>
/// The compiler asked what an edit did, over two small projects on disk — a library and an app that references it —
/// so the real design-time build hands out the real command lines. Nothing here writes a source file: every edit is a
/// before and an after held in memory, which is also what a dry run asks.
/// </summary>
[TestClass]
[DoNotParallelize]
public class CompileHostTests
{
    private static string _root = "";
    private static CompileHost _host = null!;
    private static readonly TimeSpan Budget = TimeSpan.FromMinutes(2);

    private const string Greeter =
        "namespace Lib;\n\npublic class Greeter\n{\n    public string Greet(string name) => \"hi \" + name;\n}\n";

    private const string Calc =
        "namespace Lib;\n\npublic class Calc\n{\n    public int Bad => Missing;\n}\n";

    private static string Lib(string file) => Path.Combine(_root, "Lib", file);
    private static string App(string file) => Path.Combine(_root, "App", file);

    private static string Linted(string file) => Path.Combine(_root, "Linted", file);
    private static string RulesDll => Path.Combine(_root, "rules", "Rules.dll");

    [ClassInitialize]
    public static void Build(TestContext _)
    {
        _root = TestTemp.CreateSubdirectory("nexa-compile-").FullName;

        Write(Lib("Lib.csproj"),
              "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>"
            + "<Nullable>enable</Nullable></PropertyGroup></Project>");
        Write(Lib("Greeter.cs"), Greeter);
        Write(Lib("Calc.cs"), Calc);
        Write(Lib("Warn.cs"), "namespace Lib;\n\npublic class Warn\n{\n    public void M() { int unused; }\n}\n");

        // Never restored: what a fresh worktree's project is before its first build.
        Write(Path.Combine(_root, "Unrestored", "Unrestored.csproj"),
              "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>"
            + "<ItemGroup><PackageReference Include=\"Newtonsoft.Json\" Version=\"13.0.3\" />"
            + "<ProjectReference Include=\"..\\Lib\\Lib.csproj\" /></ItemGroup></Project>");
      Write(Path.Combine(_root, "Unrestored", "Thing.cs"), "public class Thing { }\n");
      Write(Path.Combine(_root, "Unrestored", "Use.cs"), "public static class Use\n{\n    public static string Run() => new Lib.Greeter().Greet(\"u\");\n}\n");

        Write(App("App.csproj"),
              "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework>"
            + "<Nullable>enable</Nullable></PropertyGroup><ItemGroup><ProjectReference Include=\"..\\Lib\\Lib.csproj\" />"
            + "</ItemGroup></Project>");
        Write(App("Program.cs"),
              "using Lib;\n\npublic static class Program\n{\n    public static string Run() => new Greeter().Greet(\"x\");\n}\n");
        Write(App("Other.cs"),
              "public class Other\n{\n    public string Greet() => \"\";\n    public string Use() => Greet();\n}\n");

        // Names an analyzer by path, as a project does once the analyzer project it references is built.
        Write(Linted("Linted.csproj"),
              "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>"
        + "<ItemGroup><Analyzer Include=\"..\\rules\\Rules.dll\" /><AdditionalFiles Include=\"View.xaml\" /><AdditionalFiles Include=\"Panel.axaml\" /></ItemGroup></Project>");
        Write(Linted("Linted.cs"), "public class Linted { }\n");
        Write(Linted("View.xaml"), "<Grid>\n  TODO\n</Grid>\n");
        Write(Linted("Panel.axaml"), "<Grid>\n  TODO\n</Grid>\n");
        BuildRule("NXT001");

        foreach (var project in new[] { App("App.csproj"), Linted("Linted.csproj") })
        {
            using var restore = Process.Start(new ProcessStartInfo("dotnet", ["restore", project, "-nologo", "-v:q"])
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            })!;
            restore.StandardOutput.ReadToEnd();
            restore.WaitForExit();
            Assert.AreEqual(0, restore.ExitCode, "the sample projects need restoring before anything can read them");
        }

        _host = new CompileHost(_root);
    }

    [ClassCleanup]
    public static void Remove()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    /// <summary>
    /// Builds the analyzer the Linted project names, as a build of an analyzer project would: the same assembly name every
    /// time, and another build of it whenever what it reports changes. It reports each type under <paramref name="id"/>, and
    /// each line of a view saying TODO under that id and a V.
    /// </summary>
    private static void BuildRule(string id)
    {
        var source = $$"""
            using System.Collections.Immutable;
            using Microsoft.CodeAnalysis;
            using Microsoft.CodeAnalysis.Diagnostics;

            [DiagnosticAnalyzer(LanguageNames.CSharp)]
            public sealed class Rule : DiagnosticAnalyzer
            {
                private static readonly DiagnosticDescriptor Descriptor =
                    new DiagnosticDescriptor("{{id}}", Microsoft.CodeAnalysis.RulesHelper.Wording.Title(), "a type named {0}", "Test", DiagnosticSeverity.Warning, true);

                private static readonly DiagnosticDescriptor ViewDescriptor =
                    new DiagnosticDescriptor("{{id}}V", "a todo", "a TODO in a view", "Test", DiagnosticSeverity.Warning, true);

                public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(Descriptor, ViewDescriptor);

                public override void Initialize(AnalysisContext context)
                {
                    context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
                    context.EnableConcurrentExecution();
                    context.RegisterSymbolAction(
                        c => c.ReportDiagnostic(Diagnostic.Create(Descriptor, c.Symbol.Locations[0], c.Symbol.Name)), SymbolKind.NamedType);
                    context.RegisterAdditionalFileAction(c =>
                    {
                        var text = c.AdditionalFile.GetText(c.CancellationToken);
                        if (text == null) return;
                        foreach (var line in text.Lines)
                            if (line.ToString().Contains("TODO"))
                                c.ReportDiagnostic(Diagnostic.Create(ViewDescriptor,
                                    Location.Create(c.AdditionalFile.Path, line.Span, text.Lines.GetLinePositionSpan(line.Span))));
                    });
                }
            }
            """;

        var runtime    = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var references = Directory.EnumerateFiles(runtime, "*.dll")
                                  .Where(p => Path.GetFileName(p) is var name
                                              && (name.StartsWith("System.", StringComparison.Ordinal) || name is "netstandard.dll" or "mscorlib.dll")
                                              && !name.Contains(".Native", StringComparison.Ordinal))
                                  .Append(typeof(DiagnosticAnalyzer).Assembly.Location)
                                  .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToList();

        // A dependency beside it named as the SDK's own analyzers' is — Microsoft.CodeAnalysis.*, and not the host's.
        Directory.CreateDirectory(Path.GetDirectoryName(RulesDll)!);
        var helperDll = Path.Combine(Path.GetDirectoryName(RulesDll)!, "Microsoft.CodeAnalysis.RulesHelper.dll");
        var helper    = CSharpCompilation.Create("Microsoft.CodeAnalysis.RulesHelper",
                            [CSharpSyntaxTree.ParseText("namespace Microsoft.CodeAnalysis.RulesHelper { public static class Wording { public static string Title() => \"a type\"; } }")],
                            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var helped    = helper.Emit(helperDll);
        Assert.IsTrue(helped.Success, string.Join("\n", helped.Diagnostics));

        var compilation = CSharpCompilation.Create("Rules", [CSharpSyntaxTree.ParseText(source)],
                                                   references.Append(MetadataReference.CreateFromFile(helperDll)),
                                                   new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var emitted = compilation.Emit(RulesDll);
        Assert.IsTrue(emitted.Success, string.Join("\n", emitted.Diagnostics));
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void AnErrorTheEditIntroduces_IsReported_AndOneThatWasThereAlreadyIsNot()
    {
        var after  = Calc.Replace("}\n", "    public int Worse => \"text\";\n}\n");
        var report = _host.Check([new SourceChange(Lib("Calc.cs"), Calc, after)], [], Budget);

        Assert.AreEqual(0, report.NotChecked.Count, string.Join("\n", report.NotChecked));
        var introduced = report.Introduced.Single();
        Assert.AreEqual("CS0029", introduced.Id, introduced.Message);
        Assert.AreEqual(6, introduced.Line);
        CollectionAssert.Contains(report.Checked.ToList(), "Lib");
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void AnErrorTheEditRemoves_IsReportedAsFixed()
    {
        var report = _host.Check([new SourceChange(Lib("Calc.cs"), Calc, Calc.Replace("Missing", "1"))], [], Budget);

        Assert.AreEqual(0, report.Introduced.Count);
        Assert.AreEqual("CS0103", report.Fixed.Single().Id);
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void ChangingASignature_ReportsTheCallerItBreaks_InTheProjectThatReferencesIt()
    {
        var after  = Greeter.Replace("Greet(string name)", "Greet(string name, int times)");
        var report = _host.Check([new SourceChange(Lib("Greeter.cs"), Greeter, after)],
                                 [App("Program.cs"), App("Other.cs")], Budget);

        var broken = report.Introduced.Single();
        Assert.AreEqual(App("Program.cs"), broken.FullPath, true, "the call in the app no longer fits");
        Assert.AreEqual("CS7036", broken.Id, broken.Message);
        CollectionAssert.Contains(report.Checked.ToList(), "App");
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void AFileNoProjectCompiles_IsNamedAsNotChecked()
    {
        var loose  = Path.Combine(_root, "loose.cs");
        var report = _host.Check([new SourceChange(loose, "class A {}", "class A { int x = \"y\"; }")], [], Budget);

        Assert.AreEqual(0, report.Introduced.Count);
        StringAssert.Contains(report.NotChecked.Single(), "no project");
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void References_FollowTheBinding_NotTheSpelling()
    {
        var declaration = Greeter.IndexOf("Greet(", StringComparison.Ordinal);
        var report = _host.FindReferences(Lib("Greeter.cs"), declaration, [App("Program.cs"), App("Other.cs")], Budget);

        Assert.IsNull(report.Error, report.Error);
        CollectionAssert.AreEquivalent(
            new[] { Lib("Greeter.cs").ToUpperInvariant(), App("Program.cs").ToUpperInvariant() },
            report.Locations.Select(l => l.FullPath.ToUpperInvariant()).ToArray(),
            "the declaration and the call in the app - not Other.Greet, which only shares the name");
        Assert.AreEqual(declaration, report.Locations.Single(l => l.FullPath.EndsWith("Greeter.cs")).Start);
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void References_AskedTogether_AreWhatEachFindsAlone()
    {
        var greet   = Greeter.IndexOf("Greet(", StringComparison.Ordinal);
        var other   = File.ReadAllText(App("Other.cs")).IndexOf("Greet()", StringComparison.Ordinal);
        ReferenceQuery[] queries =
        [
            new(Lib("Greeter.cs"), greet, [App("Program.cs"), App("Other.cs")]),
            new(App("Other.cs"), other, [App("Program.cs")]),
            new(Lib("Greeter.cs"), 0, [App("Program.cs")]),
        ];

        var together = _host.FindReferences(queries, Budget);

        Assert.AreEqual(queries.Length, together.Count, "one report for each query, in order");
        for (var i = 0; i < queries.Length; i++)
        {
            var alone = _host.FindReferences(queries[i].DeclarationFile, queries[i].Position, queries[i].CandidateFiles, Budget);
            Assert.AreEqual(alone.Error, together[i].Error, $"query {i}");
            CollectionAssert.AreEquivalent(alone.Locations.ToArray(), together[i].Locations.ToArray(), $"query {i}");
        }
        Assert.IsNotNull(together[2].Error, "nothing is declared at the start of the file");
        Assert.AreEqual(2, together[1].Locations.Count, "Other.Greet and its call beside it - not Greeter.Greet in Program.cs");
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void AProjectNeverRestored_IsNamedAsNotChecked_RatherThanEveryPackageUseBeingAnError()
    {
        var file   = Path.Combine(_root, "Unrestored", "Thing.cs");
        var report = _host.Check([new SourceChange(file, "public class Thing { }\n",
                                                   "public class Thing { Newtonsoft.Json.JsonConvert? x; }\n")], [], Budget);

        Assert.AreEqual(0, report.Introduced.Count, string.Join("\n", report.Introduced.Select(p => $"{p.Id} {p.Message}")));
        StringAssert.Contains(report.NotChecked.Single(), "not restored");
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void ProjectsNotCheckedForOneReason_AreNamedInOneLine()
    {
        // A fresh worktree: nothing restored, and one line saying so rather than one per project.
        var changes = new List<SourceChange>
        {
            new(Path.Combine(_root, "Unrestored", "Thing.cs"), "public class Thing { }\n", "public class Thing { int y; }\n"),
        };
        foreach (var name in new[] { "Second", "Third" })
        {
            Write(Path.Combine(_root, name, $"{name}.csproj"),
                  "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            Write(Path.Combine(_root, name, "A.cs"), "public class A { }\n");
            changes.Add(new SourceChange(Path.Combine(_root, name, "A.cs"), "public class A { }\n", "public class A { int x; }\n"));
        }

        var line = _host.Check(changes, [], Budget).NotChecked.Single();

        StringAssert.StartsWith(line, "3 - ");
        foreach (var name in new[] { "Unrestored", "Second", "Third" }) StringAssert.Contains(line, name);
        StringAssert.Contains(line, "not restored");
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void AUseOfWhatANeverBuiltDependencyDeclares_IsNotAnErrorTheEditIntroduced()
    {
        // Lib is restored and never built, so the app's reference to it names a file that is not there. Read from Lib's
        // sources instead, the new use binds; read from disk, it was an error only on the after side.
        const string before = "using Lib;\n\npublic static class Program\n{\n    public static string Run() => new Greeter().Greet(\"x\");\n}\n";
        var after = before.Replace("}\n", "    public static int Also() => new Calc().Bad;\n}\n");

        var report = _host.Check([new SourceChange(App("Program.cs"), before, after)], [], Budget);

        Assert.AreEqual(0, report.Introduced.Count, string.Join("\n", report.Introduced.Select(p => $"{p.Id} {p.Message}")));
    }

    [TestMethod]
    [CoversNode("graph-ask-diagnostics")]
    public void Diagnostics_ReportAProjectsWarningsWhereTheyAre_AndOnlyTheIdsAskedFor()
    {
        var all    = _host.Diagnostics([], [Lib("Lib.csproj")], null, Budget);
        var unused = all.Found.Single(d => d.Id == "CS0168");

        Assert.AreEqual(Lib("Warn.cs"), unused.FullPath, true);
        Assert.AreEqual(5, unused.Line);
        Assert.AreEqual("warning", unused.Severity);
        Assert.IsTrue(all.Found.Any(d => d.Id == "CS0103"), "an error is reported too");

        var only = _host.Diagnostics([Lib("Warn.cs")], [], new Regex("CS0168"), Budget);
        Assert.AreEqual("CS0168", only.Found.Single().Id, "one file, one id");
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void References_AreFoundInAProjectNeverRestored_SinceAMissingPackageDoesNotStopOurOwnTypesBinding()
    {
        var declaration = Greeter.IndexOf("Greet(", StringComparison.Ordinal);
        var use         = Path.Combine(_root, "Unrestored", "Use.cs");

        var report = _host.FindReferences(Lib("Greeter.cs"), declaration, [use], Budget);

        Assert.IsNull(report.Error, report.Error);
        Assert.IsTrue(report.Locations.Any(l => string.Equals(l.FullPath, use, StringComparison.OrdinalIgnoreCase)),
                      "found by binding, not left to a search by spelling: " + string.Join("; ", report.NotChecked));
    }

    [TestMethod]
    [CoversNode("graph-ask-diagnostics")]
    public void ARebuiltAnalyzer_IsTheBuildThatRuns_RatherThanNoneAtAll()
    {
        var rules = new Regex(@"^NXT\d+$");

        BuildRule("NXT001");
        var before = _host.Diagnostics([], [Linted("Linted.csproj")], rules, Budget);
        Assert.AreEqual("NXT001", before.Found.Single().Id, string.Join("\n", before.NotChecked));

        // The same assembly name, another build of it: a process that kept the first build could load neither.
        BuildRule("NXT002");
        var after = _host.Diagnostics([], [Linted("Linted.csproj")], rules, Budget);
        Assert.AreEqual("NXT002", after.Found.Single().Id, string.Join("\n", after.NotChecked));
    }

    [TestMethod]
    [CoversNode("graph-ask-diagnostics")]
    public void AnAnalyzerThatWillNotLoad_IsNamedAsNotChecked_RatherThanFindingNothing()
    {
        File.WriteAllText(RulesDll, "not an assembly");
        try
        {
            var report = _host.Diagnostics([], [Linted("Linted.csproj")], new Regex(@"^NXT\d+$"), Budget);

            Assert.AreEqual(0, report.Found.Count);
            Assert.IsTrue(report.NotChecked.Any(n => n.Contains("Rules.dll would not load", StringComparison.Ordinal)),
                          string.Join("\n", report.NotChecked));
        }
        finally { BuildRule("NXT001"); }
    }

    [TestMethod]
    [CoversNode("graph-ask-diagnostics")]
    public void Diagnostics_NameWhatAnsweredForEachProject()
    {
        var report = _host.Diagnostics([], [Linted("Linted.csproj")], new Regex(@"^NXT\d+$"), Budget);

        StringAssert.Matches(report.Checked.Single(), new Regex(@"^Linted \(\d+ C# file\(s\), 2 additional\) by Rule$"));
    }

    [TestMethod]
    [CoversNode("graph-ask-diagnostics")]
    public void Diagnostics_ForAnIdNothingReports_AreNotChecked_RatherThanClean()
    {
        var report = _host.Diagnostics([], [Linted("Linted.csproj")], new Regex("^NXUI001$"), Budget);

        Assert.AreEqual(0, report.Checked.Count);
        Assert.IsTrue(report.NotChecked.Any(n => n.Contains("nothing it runs reports", StringComparison.Ordinal)), string.Join("\n", report.NotChecked));
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    [DataRow("View.xaml")]
    [DataRow("Panel.axaml")]
    public void AnEditToAView_IsCheckedByTheAnalyzersItIsHandedTo_BeforeAndAfter(string name)
    {
        var view = Linted(name);

        var fixing = _host.Check([new SourceChange(view, "<Grid>\n  TODO\n  TODO\n</Grid>\n", "<Grid>\n  TODO\n</Grid>\n")], [], Budget);
        Assert.IsNotNull(fixing.Views, string.Join("\n", fixing.NotChecked));
        Assert.AreEqual(1, fixing.Views.Fixed.Count, "the TODO taken out");
        Assert.AreEqual(0, fixing.Views.Introduced.Count);
        Assert.AreEqual(1, fixing.Views.Standing, "and the one left is said to be there already");

        var breaking = _host.Check([new SourceChange(view, "<Grid>\n</Grid>\n", "<Grid>\n  TODO\n</Grid>\n")], [], Budget);
        var added    = breaking.Views!.Introduced.Single();
        StringAssert.EndsWith(added.Id, "V");
        Assert.AreEqual(2, added.Line, "where it is");
    }

    [TestMethod]
    [CoversNode("syntax-compile-check")]
    public void ACleanCheck_SaysWhatItCovered()
    {
        var report = _host.Check([new SourceChange(Lib("Greeter.cs"), Greeter, Greeter.Replace("hi ", "hello "))], [], Budget);

        Assert.AreEqual(0, report.Introduced.Count, string.Join("\n", report.NotChecked));
        Assert.AreEqual(1, report.Files, "the file compared");
        Assert.IsNotNull(report.Loaded, "and whether it had to load its project to say so");
    }

    /// <summary>
    /// An edit reaching most of the repository runs out of its loading budget with dozens of projects still to load. Each was
    /// a pool thread waiting its turn at the one lock, which left a process with none to answer anyone with - and a project met
    /// twice was loaded twice.
    /// </summary>
    [TestMethod]
    public void ProjectsLeftForLater_AreLoadedOnceEach_WithoutHoldingPoolThreads()
    {
        const int Projects = 12;
        var root = Directory.CreateTempSubdirectory("nexa-warm-").FullName;
        try
        {
            var changes = new List<SourceChange>();
            for (var i = 0; i < Projects; i++)
            {
                var dir = Path.Combine(root, $"P{i}");
                Write(Path.Combine(dir, $"P{i}.csproj"), "<Project />");
                Write(Path.Combine(dir, "obj", "project.assets.json"), "{}");
                changes.Add(new SourceChange(Path.Combine(dir, "View.axaml"), "<A/>", "<B/>"));     // the project is met for its view…
                changes.Add(new SourceChange(Path.Combine(dir, "Code.cs"), "class A;", "class B;"));  // …and again for its code
            }

            var builder = new CountingBuilder();
            var report  = new CompileHost(root, builder).Check(changes, [], budget: TimeSpan.FromTicks(-1));
            Assert.IsTrue(report.NotChecked.Any(line => line.Contains("loading now")), string.Join("\n", report.NotChecked));

            Assert.IsTrue(SpinWait.SpinUntil(() => builder.Asked.Distinct().Count() == Projects, TimeSpan.FromSeconds(20)), "every one is loaded");
            Thread.Sleep(300);                               // room for a second load of one, if it were coming
            Assert.AreEqual(Projects, builder.Asked.Count, "and none twice");
    Assert.AreEqual(1, builder.Builds, "all in one build");
            Assert.AreEqual(0, builder.OnPoolThreads, "on no thread the pool lends");
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>Builds nothing, and remembers what it was asked for, how often, and from what kind of thread.</summary>
    private sealed class CountingBuilder(Action? building = null) : IDesignTimeBuilder
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Asked = new();
        public int Builds;
        public int OnPoolThreads;

        public IReadOnlyList<(IReadOnlyList<string>? Args, string? Error)> CommandLinesOf(IReadOnlyList<string> csprojs, CancellationToken cancellation)
        {
            Interlocked.Increment(ref Builds);
            if (Thread.CurrentThread.IsThreadPoolThread) Interlocked.Increment(ref OnPoolThreads);
            foreach (var csproj in csprojs) Asked.Enqueue(csproj);
            building?.Invoke();
            return [.. csprojs.Select(_ => ((IReadOnlyList<string>?)null, (string?)"nothing is built here"))];
        }
    }

    /// <summary>A design-time build takes seconds and touches nothing the host holds, so a question that needs none is not
    /// kept waiting by one that does.</summary>
    [TestMethod]
    public void AQuestionNeedingNoBuild_IsAnsweredWhileAnotherIsBuilding()
    {
        var root = Directory.CreateTempSubdirectory("nexa-lock-").FullName;
        using var building = new ManualResetEventSlim();
        using var release  = new ManualResetEventSlim();
        try
        {
            Write(Path.Combine(root, "Slow", "Slow.csproj"), "<Project />");
            Write(Path.Combine(root, "Slow", "obj", "project.assets.json"), "{}");
            var host = new CompileHost(root, new CountingBuilder(() => { building.Set(); release.Wait(TimeSpan.FromSeconds(30)); }));

            var slow = Task.Factory.StartNew(() => host.Check([new SourceChange(Path.Combine(root, "Slow", "A.cs"), "class A;", "class B;")], [], Budget),
                                             CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Assert.IsTrue(building.Wait(TimeSpan.FromSeconds(20)), "one check is waiting for a build");

            var other = Task.Factory.StartNew(() => host.Check([new SourceChange(Path.Combine(root, "loose.cs"), "class A;", "class B;")], [], Budget),
                                              CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            Assert.IsTrue(other.Wait(TimeSpan.FromSeconds(10)), "another is answered meanwhile");
            Assert.IsFalse(slow.IsCompleted);

            release.Set();
            Assert.IsTrue(slow.Wait(TimeSpan.FromSeconds(20)));
        }
        finally
        {
            release.Set();
            Directory.Delete(root, recursive: true);
        }
    }
}
