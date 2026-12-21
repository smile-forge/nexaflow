using System;
using System.Collections.Immutable;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Nexaflow.Analyzers.Ui;

/// <summary>
/// <b>NXUI002</b> — a <c>NexaTextSurface</c> in a view has to name the language its content is written in (<c>WrittenIn</c>).
/// <para>
/// Content is never read in a language nobody named: a surface shows nothing until it is told one, and a surface shown in a window
/// without one throws — so a markdown document is <c>markdown</c> because its page says so. The name may be written as text, as a
/// binding or as a property element: what a binding comes to is the page's to answer, and the surface throws on a name that never
/// arrives. It is an error, because a surface left unnamed is a page that fails the first time it is opened.
/// </para>
/// </summary>
[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class XamlWrittenInAnalyzer : DiagnosticAnalyzer
{
    private const string Surface = "NexaTextSurface";
    private const string WrittenIn = "WrittenIn";

    private static readonly DiagnosticDescriptor NoLanguageNamed = new(
        "NXUI002",
        "NexaTextSurface does not name the language its content is written in",
        "<NexaTextSurface> sets no WrittenIn, so it throws when it is shown. Name the language its content is written in: WrittenIn=\"markdown\" for a markdown document, or a binding to the page's language.",
        "Ui", DiagnosticSeverity.Error, isEnabledByDefault: true,
        description: "Every NexaTextSurface names the language its content is written in: its engine is made with that language, and nothing is shown in a language nobody named.",
        // The subject is an AdditionalFile, so the only place to look at it is compilation end (see XamlAutomationIdAnalyzer).
        customTags: WellKnownDiagnosticTags.CompilationEnd);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } = ImmutableArray.Create(NoLanguageNamed);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterAdditionalFileAction(Analyze);
    }

    private static void Analyze(AdditionalFileAnalysisContext ctx)
    {
        if (XamlViews.Read(ctx) is not var (view, text)) return;

        foreach (var surface in view.Descendants().Where(element => element.Name.LocalName == Surface && !NamesItsLanguage(element)))
            ctx.ReportDiagnostic(Diagnostic.Create(NoLanguageNamed, XamlViews.LocationOf(ctx.AdditionalFile.Path, text, surface)));
    }

    /// <summary>Whether <paramref name="surface"/> names a language: a <c>WrittenIn</c> that says something, or a <c>NexaTextSurface.WrittenIn</c> element.</summary>
    private static bool NamesItsLanguage(XElement surface) =>
        surface.Attributes().Any(attribute => attribute.Name.LocalName == WrittenIn && !string.IsNullOrWhiteSpace(attribute.Value))
        || surface.Elements().Any(element => element.Name.LocalName == $"{Surface}.{WrittenIn}");
}
