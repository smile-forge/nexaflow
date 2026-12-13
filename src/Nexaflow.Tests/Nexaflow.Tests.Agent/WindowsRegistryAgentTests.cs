using System.Text.Json.Nodes;

using Microsoft.Win32;

using Nexaflow.Features.WindowsRegistry.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the registry page, rooted at a key the test makes under <c>HKCU\Software\Nexaflow.Tests</c> and removes: what the
/// model is told of it, what the reads answer and what the two writes leave in it. Nothing outside that key is written, and no write
/// needs elevating.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("win-registry-ai-act")]
public class WindowsRegistryAgentTests
{
    /// <summary>The page rooted at a key holding two values and one subkey with a value of its own.</summary>
    private static void OnUi(Func<OpenedPage, RegistryKey, string, Task> body)
    {
        var path = $@"Software\Nexaflow.Tests\{Guid.NewGuid():N}";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(path, writable: true);
            key.SetValue("Greeting", "hello", RegistryValueKind.String);
            key.SetValue("Retries", 3, RegistryValueKind.DWord);
            using (var child = key.CreateSubKey("Child"))
                child.SetValue("Inner", "deeper", RegistryValueKind.String);

            AgentTest.OnUi(PageSamples.Registry(path), page => body(page, key, path));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    private static RegistryViewModel Model(OpenedPage page) => (RegistryViewModel)page.ViewModel;

    private static JsonObject Value(string name, string value, string? type = null)
    {
        var arguments = new JsonObject { ["name"] = name, ["value"] = value };
        if (type is not null) arguments["type"] = type;
        return arguments;
    }

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:WindowsRegistry")]
    [CoversNode("win-registry-ai-context")]
    public void TheModelIsToldWhereThePageIsAndWhatTheKeyHolds() => OnUi(async (page, _, path) =>
    {
        var asked = await page.AskAsync("Where am I?", ModelPlays.Answering("At a test key."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, $@"HKCU\{path}");
        StringAssert.Contains(told, "(1 subkey, 3 values)");
        Assert.IsFalse(told.Contains("hello"), "what a value holds is read by asking for it");
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_list_subkeys")]
    [CoversNode("win-registry-ai-act-registry-list-subkeys")]
    public void ListSubkeys_NamesThoseBelow_AndSaysWhenThereIsNoSuchKey() => OnUi(async (page, _, _) =>
    {
        var run = await page.CalledAsync("registry_list_subkeys");

        run.AssertCalledOnce("registry_list_subkeys");
        StringAssert.Contains(run.AnswerToStep(0), "Child");

        var missing = await page.CalledAsync("registry_list_subkeys", new JsonObject { ["path"] = "Northwind" });
        StringAssert.Contains(missing.AnswerToStep(0), "There is no readable key");

        var above = await page.CalledAsync("registry_list_subkeys", new JsonObject { ["path"] = @"..\.." });
        StringAssert.Contains(above.AnswerToStep(0), "Only downward");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_get_values")]
    [CoversNode("win-registry-ai-act-registry-get-values")]
    public void GetValues_ReadsTheKey_AndMovesThePageToTheOneAsked() => OnUi(async (page, _, path) =>
    {
        var run = await page.CalledAsync("registry_get_values");

        run.AssertCalledOnce("registry_get_values");
        StringAssert.Contains(run.AnswerToStep(0), "hello");
        StringAssert.Contains(run.AnswerToStep(0), "Retries");

        var missing = await page.CalledAsync("registry_get_values", new JsonObject { ["path"] = "Northwind" });
        StringAssert.Contains(missing.AnswerToStep(0), "There is no readable key");
        Assert.AreEqual($@"HKCU\{path}", Model(page).CurrentKeyPath, "the page does not go to a key that is not there");

        var below = await page.CalledAsync("registry_get_values", new JsonObject { ["path"] = "Child" });
        StringAssert.Contains(below.AnswerToStep(0), "deeper");
        Assert.AreEqual($@"HKCU\{path}\Child", Model(page).CurrentKeyPath);
    });

    // ── Writing, under the test's own key ─────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_set_value")]
    [CoversNode("win-registry-ai-act-registry-set-value")]
    public void SetValue_AsksFirst_AndChangesOnlyAValueThatIsThere() => OnUi(async (page, key, _) =>
    {
        var declined = await page.CalledAsync("registry_set_value", Value("Greeting", "goodbye"),
                                              approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual("hello", key.GetValue("Greeting"));

        var run = await page.CalledAsync("registry_set_value", Value("Greeting", "goodbye"));

        run.AssertCalledOnce("registry_set_value");
        Assert.AreEqual("goodbye", key.GetValue("Greeting"));
        Assert.AreEqual("goodbye", Model(page).Values.Single(v => v.RawName == "Greeting").Data);

        var absent = await page.CalledAsync("registry_set_value", Value("Absent", "x", "String"));

        StringAssert.Contains(absent.AnswerToStep(0), "Value 'Absent' does not exist");
        Assert.IsNull(key.GetValue("Absent"), "a change makes nothing new");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/registry_insert_value")]
    [CoversNode("win-registry-ai-act-registry-insert-value")]
    public void InsertValue_AsksFirst_AndWritesOverNothing() => OnUi(async (page, key, _) =>
    {
        var declined = await page.CalledAsync("registry_insert_value", Value("Limit", "0x10", "DWord"),
                                              approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.IsNull(key.GetValue("Limit"));

        var run = await page.CalledAsync("registry_insert_value", Value("Limit", "0x10", "DWord"));

        run.AssertCalledOnce("registry_insert_value");
        Assert.AreEqual(16, key.GetValue("Limit"));
        Assert.AreEqual(RegistryValueKind.DWord, key.GetValueKind("Limit"));

        var taken = await page.CalledAsync("registry_insert_value", Value("Greeting", "over", "String"));

        StringAssert.Contains(taken.AnswerToStep(0), "Value 'Greeting' already exists");
        Assert.AreEqual("hello", key.GetValue("Greeting"));
    });

    [TestMethod]
    [AgentCovers("action:WindowsRegistry/Registry_PromptConfirm")]
    [CoversNode("win-registry-ai-act-registry-set-value")]
    public void ThePromptsOk_WritesWhatTheSetToolWrites() => OnUi(async (page, key, _) =>
    {
        Model(page).EditValueCommand.Execute(Model(page).Values.Single(v => v.RawName == "Greeting"));
        Model(page).InputPrompt!.Value = "goodbye";
        page.Settle();
        page.Press("Registry_PromptConfirm");
        await page.SettleUntilAsync(() => key.GetValue("Greeting") as string == "goodbye", "the prompt's OK writes the value");
        var byHand = (Data: key.GetValue("Greeting"), Kind: key.GetValueKind("Greeting"));

        key.SetValue("Greeting", "hello", RegistryValueKind.String);
        await page.CalledAsync("registry_set_value", Value("Greeting", "goodbye"));

        Assert.AreEqual(byHand, (key.GetValue("Greeting"), key.GetValueKind("Greeting")));
    });

    // ── Searching ─────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/search_page")]
    [CoversNode("win-registry-search")]
    public void SearchPage_FindsKeysByWhatTheirValuesHold_AndStaysWhereItIs() => OnUi(async (page, _, path) =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "deeper" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), $@"id=HKCU\{path}\Child");
        Assert.AreEqual($@"HKCU\{path}", Model(page).CurrentKeyPath, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:WindowsRegistry/show_search_results")]
    [CoversNode("win-registry-search")]
    public void ShowSearchResults_GoesToTheKeyChosen() => OnUi(async (page, _, path) =>
    {
        var chosen = System.Text.Json.JsonSerializer.Serialize(new { ids = new[] { $@"HKCU\{path}\Child" } });
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"deeper"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", chosen),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Take me there.", model);

        Assert.AreEqual($@"HKCU\{path}\Child", Model(page).CurrentKeyPath);
    });
}
