using System.Text.Json.Nodes;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The tools a feature offers the assistant wherever the person is, asked from a file pane: the help Nexaflow ships and the
/// kinds of content its Markdown draws.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("help-ai-tools")]
public class StandingToolsAgentTests
{
    private static void Answers(string tool, JsonObject? arguments, params string[] expected) =>
        AgentTest.OnUi(PageSamples.Folder(TestTemp.CreateSubdirectory("agent-help-").FullName), async page =>
        {
            var answer = await page.AnsweredAsync(tool, arguments);
            foreach (var part in expected) StringAssert.Contains(answer, part);
        });

    [TestMethod]
    [AgentCovers("tool:standing/list_help_topics")]
    public void TheHelpPages_AreListedByIdAndTitle() => Answers("list_help_topics", null, "help page(s)", "id=Markdown | ");

    [TestMethod]
    [AgentCovers("tool:standing/search_help")]
    public void SearchingTheHelp_NamesThePagesThatSayIt() =>
        Answers("search_help", new JsonObject { ["query"] = "pie chart" }, "mention 'pie chart'", "id=Markdown");

    [TestMethod]
    [AgentCovers("tool:standing/read_help")]
    public void AHelpPage_IsReadWhole() => Answers("read_help", new JsonObject { ["topic"] = "Markdown" }, "# ");

    [TestMethod]
    [AgentCovers("tool:standing/get_markdown_syntaxes")]
    public void TheKindsOfContent_AreNamed() => Answers("get_markdown_syntaxes", null, "Pie chart");

    [TestMethod]
    [AgentCovers("tool:standing/get_markdown_syntax")]
    public void HowToWriteOneKind_IsGivenWithItsExamples() =>
        Answers("get_markdown_syntax", new JsonObject { ["name"] = "Pie chart" }, "```", "pie");
}
