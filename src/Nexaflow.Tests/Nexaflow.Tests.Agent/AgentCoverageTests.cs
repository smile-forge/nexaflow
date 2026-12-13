using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent tests, held to what the code offers a model: every page's context and every tool a page, viewlet or the features
/// offer is proved by an agent test or listed in <c>still-to-cover.txt</c>, and every button a user can press has an agent tool that
/// does the same or is listed in <c>actions-without-a-tool.txt</c> — a ratchet each, which only shrinks. The AI journey suite's tools,
/// the leaves under each feature's <c>…-ai-act</c> node in the product tree, are held here too: a tool an agent test proves needs no AI
/// journey, so what neither proves stays in that suite's <c>still-to-cover.txt</c>.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("agent coverage ledger")]
public class AgentCoverageTests
{
    [TestMethod]
    public void Every_page_context_and_tool_is_proved_by_an_agent_test_or_still_to_cover()
    {
        IReadOnlySet<string> keys = new HashSet<string>();
        UiTurns.OnUi(async () => keys = (await AgentCoverageKeys.OfPagesAsync()).Keys);
        Assert.IsTrue(keys.Count(key => key.StartsWith("context:", StringComparison.Ordinal)) > 20,
                      "only a few pages were found; the feature manager's catalog was not read");

        var problems = AgentLedger.Problems(AgentLedger.StillToCoverFile, keys, AgentCoverageKeys.Opened(), "context", "open", "tool");

        Assert.AreEqual(0, problems.Count, "The agent tests' pages and tools:\n  " + string.Join("\n  ", problems));
    }

    [TestMethod]
    public void Every_ai_tool_the_tree_names_is_proved_by_an_agent_test_or_an_ai_journey_or_still_to_cover()
    {
        if (LiveProductTree.TryLoad() is not { } tree) return;   // the tree is gitignored: a dev-time guard, as JourneySuiteCoverageTests is
        AgentToolInventory? offered = null;
        UiTurns.OnUi(async () => offered = await AgentCoverageKeys.OfPagesAsync());

        var leaves   = JourneySuiteLedger.AiActLeaves(tree);
        var proved   = AgentLedger.AiActKeysProved(leaves, offered!);
        var problems = JourneySuiteLedger.Problems(JourneySuite.Ai, "ai", leaves.Select(leaf => leaf.Key).ToHashSet(StringComparer.Ordinal), proved);

        Assert.AreEqual(0, problems.Count, "The AI suite's tools:\n  " + string.Join("\n  ", problems));
    }

    [TestMethod]
    public void Every_user_action_has_an_agent_tool_that_does_it_or_is_listed_without_one()
    {
        var actions = AgentCoverageKeys.OfActions();
        Assert.IsTrue(actions.Count > 100, $"only {actions.Count} button(s) found in the features' views; the scan did not read them");

        var problems = AgentLedger.Problems(AgentLedger.ActionsWithoutToolFile, actions, new HashSet<string>(), "action");

        Assert.AreEqual(0, problems.Count, "The features' buttons:\n  " + string.Join("\n  ", problems));
    }

    [TestMethod]
    public void An_action_without_a_tool_says_it_is_a_gap_or_why_it_needs_none()
    {
        var unsaid = AgentLedger.ActionEntriesWithoutAReason();

        Assert.AreEqual(0, unsaid.Count,
                        "Each entry of actions-without-a-tool.txt says `gap` (it should have a tool), `no-tool:` and why not, or `unreviewed`:\n  " + string.Join("\n  ", unsaid));
    }

    [TestMethod]
    public void Every_cover_an_agent_test_declares_is_on_a_test()
    {
        var problems = AgentLedger.CoversNothingRuns();

        Assert.AreEqual(0, problems.Count, "Covers declared where nothing runs them:\n  " + string.Join("\n  ", problems));
    }
}
