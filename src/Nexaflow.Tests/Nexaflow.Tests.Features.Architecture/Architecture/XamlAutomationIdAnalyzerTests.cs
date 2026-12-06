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
/// What <see cref="XamlAutomationIdAnalyzer"/> (NXUI001) holds a view to: every button carries an AutomationId, in a WPF view
/// and in an Avalonia one alike — an id given by a binding counting as one — except a button that is another control's
/// chrome. Each view is handed to it as the build hands it one, an additional file of a compilation of its own.
/// </summary>
[TestClass]
[NoCoverage("whole-repo architecture guard; maps to no single product node")]
public class XamlAutomationIdAnalyzerTests
{
    private sealed class View(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private const string Avalonia = """xmlns="https://github.com/avaloniaui" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" """;
    private const string Wpf = """xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" """;

    /// <summary>The NXUI001 reports for <paramref name="text"/> handed over as <paramref name="path"/>: each at its line.</summary>
    private static List<int> Reported(string path, string text)
    {
        var compilation = CSharpCompilation.Create("Views", [CSharpSyntaxTree.ParseText("class Empty { }")],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var options = new AnalyzerOptions(ImmutableArray.Create<AdditionalText>(new View(path, text)));

        return [.. compilation.WithAnalyzers(ImmutableArray.Create<DiagnosticAnalyzer>(new XamlAutomationIdAnalyzer()), options)
                              .GetAnalyzerDiagnosticsAsync().Result
                              .Where(d => d.Id == "NXUI001")
                              .Select(d => d.Location.GetLineSpan().StartLinePosition.Line + 1)
                              .OrderBy(line => line)];
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void AButtonWithNoId_IsReported_InAnAvaloniaViewAsInAWpfOne()
    {
        var view = """

            <StackPanel>
                <Button Content="Refresh"/>
                <ToggleButton Content="Pin"/>
                <HyperlinkButton Content="Website"/>
            </StackPanel>
            """;

        CollectionAssert.AreEqual(new[] { 3, 4, 5 }, Reported("src/Feature/Views/Page.axaml", $"<UserControl {Avalonia}>{view}</UserControl>"));
        CollectionAssert.AreEqual(new[] { 3, 4, 5 }, Reported("src/Feature/Views/Page.xaml", $"<UserControl {Wpf}>{view}</UserControl>"));
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void AnIdGivenAsTextOrByABinding_IsAnId()
    {
        var view = $"""
            <UserControl {Avalonia}>
                <StackPanel>
                    <Button AutomationProperties.AutomationId="SysInfo_Refresh"/>
                    <Button AutomationProperties.AutomationId="{"{"}CompiledBinding $parent[UserControl].AutomationIdClear{"}"}"/>
                    <Button AutomationProperties.AutomationId=""/>
                </StackPanel>
            </UserControl>
            """;

        CollectionAssert.AreEqual(new[] { 5 }, Reported("src/Feature/Views/Page.axaml", view), "only the empty id is no id");
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void AButtonThatIsAnotherControlsChrome_IsNotReported()
    {
        var theme = $"""
            <ResourceDictionary {Avalonia}>
                <ControlTheme x:Key="Chip" TargetType="ListBoxItem">
                    <Setter Property="Template">
                        <ControlTemplate>
                            <Button Content="x"/>
                        </ControlTemplate>
                    </Setter>
                    <Setter Property="Tag">
                        <Button Content="part of the theme, not of a page"/>
                    </Setter>
                </ControlTheme>
                <ControlTemplate x:Key="Bare">
                    <RepeatButton/>
                </ControlTemplate>
            </ResourceDictionary>
            """;

        Assert.AreEqual(0, Reported("src/Visuals/Themes/Generic.axaml", theme).Count);
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void APropertyElement_IsNotAButton()
    {
        var view = $"""
            <UserControl {Avalonia}>
                <Button AutomationProperties.AutomationId="Page_Go">
                    <Button.Styles/>
                </Button>
            </UserControl>
            """;

        Assert.AreEqual(0, Reported("src/Feature/Views/Page.axaml", view).Count);
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void OnlyViewsAreRead_NotBuildOutputOrOtherFiles()
    {
        var view = $"<UserControl {Avalonia}><Button/></UserControl>";

        Assert.AreEqual(0, Reported("src/Feature/obj/Debug/Page.axaml", view).Count, "a copy under obj/ is no view anybody edits");
        Assert.AreEqual(0, Reported("src/Feature/Views/Page.xml", view).Count, "only .xaml and .axaml are views");
    }
}
