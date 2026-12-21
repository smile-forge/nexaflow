using System.Collections.Immutable;
using System.Threading;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

using Nexaflow.Analyzers.Ui;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Architecture;

/// <summary>
/// What <see cref="XamlWrittenInAnalyzer"/> (NXUI002) holds a view to: every <c>NexaTextSurface</c> names the language its content is
/// written in — as text, a binding or a property element. Each view is handed to it as the build hands it one, an additional file of a
/// compilation of its own.
/// </summary>
[TestClass]
[NoCoverage("whole-repo architecture guard; maps to no single product node")]
public class XamlWrittenInAnalyzerTests
{
    private sealed class View(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private const string Avalonia = """xmlns="https://github.com/avaloniaui" xmlns:text="using:Nexaflow.Visuals.Avalonia.Text" """;

    /// <summary>The NXUI002 reports for <paramref name="text"/> handed over as <paramref name="path"/>: each at its line.</summary>
    private static List<int> Reported(string path, string text)
    {
        var compilation = CSharpCompilation.Create("Views", [CSharpSyntaxTree.ParseText("class Empty { }")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var options = new AnalyzerOptions(ImmutableArray.Create<AdditionalText>(new View(path, text)));

        return [.. compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new XamlWrittenInAnalyzer()), options)
                              .GetAnalyzerDiagnosticsAsync().Result
                              .Where(d => d.Id == "NXUI002")
                              .Select(d => d.Location.GetLineSpan().StartLinePosition.Line + 1)
                              .OrderBy(line => line)];
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void ASurfaceNamingNoLanguage_IsReported_HoweverTheOthersNameTheirs()
    {
        var view = $$"""
            <UserControl {{Avalonia}}>
                <StackPanel>
                    <text:NexaTextSurface WrittenIn="markdown" Document="{Binding Notes}"/>
                    <text:NexaTextSurface Document="{Binding Source}" WrittenIn="{Binding WrittenIn}"/>
                    <text:NexaTextSurface>
                        <text:NexaTextSurface.WrittenIn>latex</text:NexaTextSurface.WrittenIn>
                    </text:NexaTextSurface>
                    <text:NexaTextSurface Document="{Binding Reply}"/>
                    <text:NexaTextSurface WrittenIn=" "/>
                </StackPanel>
            </UserControl>
            """;

        CollectionAssert.AreEqual(new[] { 8, 9 }, Reported("src/Feature/Views/Page.axaml", view),
            "a surface naming nothing, or only blanks, is reported; text, a binding and a property element each name a language");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void ASurfaceInBuildOutput_IsNotReported()
    {
        var view = $"""<UserControl {Avalonia}><text:NexaTextSurface/></UserControl>""";

        Assert.HasCount(1, Reported("src/Feature/Views/Page.axaml", view), "a view's own unnamed surface is reported");
        Assert.IsEmpty(Reported("src/Feature/obj/Debug/Views/Page.axaml", view), "the copy a build writes is nobody's to fix");
    }
}
