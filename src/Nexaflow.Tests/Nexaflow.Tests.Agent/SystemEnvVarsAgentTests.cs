using System.Text.Json.Nodes;

using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.SystemInfo.Models;
using Nexaflow.Features.SystemInfo.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the environment variables page, over a made-up machine's variables (<see cref="FakeEnvVars"/>): a user variable is
/// written to them in memory, and a machine one is an elevated run the test's shell records (<see cref="DoubledShell"/>). No
/// variable of this computer is read or written.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("sysinfo-ai-act")]
public class SystemEnvVarsAgentTests
{
    private static void OnUi(Func<OpenedPage, FakeEnvVars, DoubledShell, Task> body, DoubledShell? shell = null)
    {
        var variables = new FakeEnvVars();
        var doubled = shell ?? new DoubledShell();
        AgentTest.OnUi(PageSamples.SystemEnvVars(variables, doubled), page => body(page, variables, doubled));
    }

    private static EnvironmentVariablesViewModel Model(OpenedPage page) => (EnvironmentVariablesViewModel)page.ViewModel;

    private static JsonObject Variable(string name, string? value = null, string? scope = null)
    {
        var arguments = new JsonObject { ["name"] = name };
        if (value is not null) arguments["value"] = value;
        if (scope is not null) arguments["scope"] = scope;
        return arguments;
    }

    private static Task Shows(OpenedPage page, string name, bool shown) => page.SettleUntilAsync(
        () => Model(page).IsContextReady && Model(page).VisibleVariables.Any(v => v.Name == name) == shown,
        $"the list was never read again to show {name} {(shown ? "there" : "gone")}");

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:SystemEnvVars")]
    [CoversNode("sysinfo-ai-context-envvars")]
    public void TheModelIsToldHowManyVariablesThereAreAndWhereThePathIsSet() => OnUi(async (page, _, _) =>
    {
        var asked = await page.AskAsync("What is set?", ModelPlays.Answering("A few things."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "2 user, 1 machine (system)");
        StringAssert.Contains(told, "PATH is set (user/no-machine)");
        Assert.IsFalse(told.Contains(@"C:\Fabrikam\tools"), "a value is read by asking for it");
    });

    [TestMethod]
    [AgentCovers("context:SystemEnvVars")]
    [CoversNode("sysinfo-ai-context-envvars")]
    public void TheModelIsToldTheVariablesCouldNotBeRead() => AgentTest.OnUi(PageSamples.SystemEnvVars(new FakeEnvVars { Fails = true }), page =>
    {
        StringAssert.Contains(page.Context, "could not be read");
        return Task.CompletedTask;
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:SystemEnvVars/get_environment_variables")]
    [CoversNode("sysinfo-ai-act-get-environment-variables")]
    public void GetEnvironmentVariables_ListsTheScopeAsked_OrBoth() => OnUi(async (page, _, _) =>
    {
        var user = await page.CalledAsync("get_environment_variables", new JsonObject { ["scope"] = "user" });

        user.AssertCalledOnce("get_environment_variables");
        StringAssert.Contains(user.AnswerToStep(0), @"CONTOSO_HOME = C:\Contoso");
        Assert.IsFalse(user.AnswerToStep(0).Contains("FABRIKAM_REGION"));

        var both = await page.CalledAsync("get_environment_variables");

        StringAssert.Contains(both.AnswerToStep(0), "CONTOSO_HOME");
        StringAssert.Contains(both.AnswerToStep(0), "FABRIKAM_REGION = north");
    });

    [TestMethod]
    [AgentCovers("tool:SystemEnvVars/get_environment_variable")]
    [CoversNode("sysinfo-ai-act-get-environment-variable")]
    public void GetEnvironmentVariable_GivesAListValueEntryByEntry() => OnUi(async (page, _, _) =>
    {
        var run = await page.CalledAsync("get_environment_variable", Variable("path"));

        run.AssertCalledOnce("get_environment_variable");
        StringAssert.Contains(run.AnswerToStep(0), "2 entries");
        StringAssert.Contains(run.AnswerToStep(0), @"C:\Fabrikam\tools");

        var missing = await page.CalledAsync("get_environment_variable", Variable("NORTHWIND"));

        StringAssert.Contains(missing.AnswerToStep(0), "Variable 'NORTHWIND' not found.");
    });

    // ── Writing ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:SystemEnvVars/set_environment_variable")]
    [CoversNode("sysinfo-ai-act-set-environment-variable")]
    public void SetEnvironmentVariable_AsksFirst_AndWritesTheUsersOwnWithNoElevation() => OnUi(async (page, variables, shell) =>
    {
        var declined = await page.CalledAsync("set_environment_variable", Variable("CONTOSO_MODE", "quiet"),
                                              approver: AgentTest.Declining());
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual(0, variables.Written.Count);

        var run = await page.CalledAsync("set_environment_variable", Variable("CONTOSO_MODE", "quiet"));

        run.AssertCalledOnce("set_environment_variable");
        CollectionAssert.AreEqual(new (string, string?)[] { ("CONTOSO_MODE", "quiet") }, variables.Written);
        StringAssert.Contains(run.AnswerToStep(0), "Set User variable CONTOSO_MODE.");
        Assert.AreEqual(0, shell.Elevations.Count);
        await Shows(page, "CONTOSO_MODE", true);
        StringAssert.Contains(page.Context, "3 user");
    });

    [TestMethod]
    [AgentCovers("tool:SystemEnvVars/set_environment_variable")]
    [CoversNode("sysinfo-ai-act-set-environment-variable")]
    public void SetEnvironmentVariable_ForTheMachine_IsAnElevatedRun_AndAnUnknownScopeWritesNowhere() => OnUi(async (page, variables, shell) =>
    {
        var unknown = await page.CalledAsync("set_environment_variable", Variable("CONTOSO_MODE", "quiet", "machin"));
        StringAssert.Contains(unknown.AnswerToStep(0), "Unknown scope 'machin'");
        Assert.AreEqual(0, variables.Written.Count);
        Assert.AreEqual(0, shell.Elevations.Count);

        var run = await page.CalledAsync("set_environment_variable", Variable("CONTOSO_MODE", "quiet", "machine"));

        var operation = shell.Elevations.Single().Operations.Single();
        Assert.AreEqual(ElevatedOps.EnvSet, operation.Op);
        Assert.AreEqual("Machine", operation.Args[ElevatedArgs.EnvTarget]);
        Assert.AreEqual("quiet", operation.Args[ElevatedArgs.EnvValue]);
        Assert.AreEqual(0, variables.Written.Count);
        StringAssert.Contains(run.AnswerToStep(0), "Could not set Machine variable CONTOSO_MODE (declined or failed).");
    });

    [TestMethod]
    [AgentCovers("tool:SystemEnvVars/delete_environment_variable")]
    [CoversNode("sysinfo-ai-act-delete-environment-variable")]
    public void DeleteEnvironmentVariable_AsksFirst_AndDeletesFromTheScopeNamed() => OnUi(async (page, variables, shell) =>
    {
        var declined = await page.CalledAsync("delete_environment_variable", Variable("CONTOSO_HOME"),
                                              approver: AgentTest.Declining());
        Assert.AreEqual(1, declined.Approver.BatchRequests);
        Assert.AreEqual(0, variables.Written.Count);

        var run = await page.CalledAsync("delete_environment_variable", Variable("CONTOSO_HOME"));

        run.AssertCalledOnce("delete_environment_variable");
        CollectionAssert.AreEqual(new (string, string?)[] { ("CONTOSO_HOME", null) }, variables.Written);
        await Shows(page, "CONTOSO_HOME", false);

        await page.CalledAsync("delete_environment_variable", Variable("FABRIKAM_REGION", scope: "machine"));

        var operation = shell.Elevations.Single().Operations.Single();
        Assert.AreEqual(ElevatedOps.EnvDelete, operation.Op);
        Assert.AreEqual("FABRIKAM_REGION", operation.Args[ElevatedArgs.EnvName]);
        Assert.AreEqual(1, variables.Written.Count);
    });

    // ── The same things, from the page's buttons ──────────────────────────────

    [TestMethod]
    [AgentCovers("action:SystemInfo/EnvVars_Save")]
    [CoversNode("sysinfo-envvars-save")]
    public void TheSaveButton_WritesWhatTheSetToolWrites() => OnUi(async (page, variables, _) =>
    {
        Model(page).SelectedVariable = Model(page).VisibleVariables.Single(v => v.Name == "CONTOSO_HOME");
        Model(page).EditValue = @"D:\Contoso";
        page.Settle();
        page.Press("EnvVars_Save");
        await Shows(page, "CONTOSO_HOME", true);

        await page.CalledAsync("set_environment_variable", Variable("CONTOSO_HOME", @"D:\Contoso"));

        Assert.AreEqual(2, variables.Written.Count);
        Assert.AreEqual(variables.Written[0], variables.Written[1]);
    });

    [TestMethod]
    [AgentCovers("action:SystemInfo/EnvVars_Delete")]
    [CoversNode("sysinfo-envvars-delete")]
    public void TheDeleteButton_DeletesWhatTheDeleteToolDeletes() => OnUi(async (page, variables, shell) =>
    {
        Model(page).SelectedVariable = Model(page).VisibleVariables.Single(v => v.Name == "CONTOSO_HOME");
        page.Settle();
        page.Press("EnvVars_Delete");
        await Shows(page, "CONTOSO_HOME", false);
        Assert.AreEqual(1, shell.Questions.Count, "the button asks before it deletes, as the tool's approval does");

        variables.User["CONTOSO_HOME"] = @"C:\Contoso";
        await page.CalledAsync("delete_environment_variable", Variable("CONTOSO_HOME"));

        Assert.AreEqual(2, variables.Written.Count);
        Assert.AreEqual(variables.Written[0], variables.Written[1]);
    });

    [TestMethod]
    [AgentCovers("action:SystemInfo/EnvVars_Add")]
    [CoversNode("sysinfo-envvars-add")]
    public void TheAddButton_MakesAnEmptyVariable_AsTheSetToolDoes() => OnUi(async (page, variables, _) =>
    {
        page.Press("EnvVars_Add");
        await Shows(page, "CONTOSO_NEW", true);

        await page.CalledAsync("set_environment_variable", Variable("CONTOSO_NEW", ""));

        Assert.AreEqual(2, variables.Written.Count);
        Assert.AreEqual(variables.Written[0], variables.Written[1]);
    }, new DoubledShell { Types = "CONTOSO_NEW" });

    // ── Searching ─────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:SystemEnvVars/search_page")]
    [CoversNode("sysinfo-envvars-search")]
    public void SearchPage_FindsByNameOrValue_AndNarrowsNothing() => OnUi(async (page, _, _) =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Fabrikam" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "id=Path");
        Assert.AreEqual(2, Model(page).VisibleVariables.Count);
    });

    [TestMethod]
    [AgentCovers("tool:SystemEnvVars/show_search_results")]
    [CoversNode("sysinfo-envvars-search")]
    public void ShowSearchResults_NarrowsTheListToTheOnesChosen() => OnUi(async (page, _, _) =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Contoso"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["Path"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Show me the path.", model);

        CollectionAssert.AreEqual(new[] { "Path" }, Model(page).VisibleVariables.Select(v => v.Name).ToArray());
    });

    [TestMethod]
    [AgentCovers("context:SystemEnvVars")]
    [CoversNode("sysinfo-ai-context-envvars")]
    public void WhatThePageShowsLeavesTheMachine_OnlyIfThePersonSaysSo() => AgentTest.OnUi(PageSamples.SystemEnvVars(), page => page.AssertNothingLeavesUnreleasedAsync());

    // ── Reading again, as the refresh button does ───────────────────────────────

    [TestMethod]
    [AgentCovers("tool:SystemEnvVars/refresh_environment_variables")]
    [AgentCovers("action:SystemInfo/EnvVars_Refresh")]
    [CoversNode("sysinfo-ai-act-refresh-environment-variables")]
    public void RefreshEnvironmentVariables_ReadsThemAgain_AsTheRefreshButtonDoes() => UiTurns.OnUi(async () =>
    {
        var handVariables = new FakeEnvVars();
        var toolVariables = new FakeEnvVars();
        using var byHand = await OpenedPage.OpenAsync(PageSamples.SystemEnvVars(handVariables));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.SystemEnvVars(toolVariables));
        handVariables.User["NORTHWIND_HOME"] = @"C:\Northwind";
        toolVariables.User["NORTHWIND_HOME"] = @"C:\Northwind";
        static bool Shows(OpenedPage page) => ((EnvironmentVariablesViewModel)page.ViewModel).VisibleVariables.Any(row => row.Name == "NORTHWIND_HOME");
            Assert.IsFalse(Shows(byTool), "the page still shows what it read before the change");

        byHand.Press("EnvVars_Refresh");
        await byHand.SettleUntilAsync(() => Shows(byHand), "the button reads the variables again");

        var run = await byTool.CalledAsync("refresh_environment_variables");

        run.AssertCalledOnce("refresh_environment_variables");
        Assert.AreEqual(0, run.Approver.BatchRequests);
        Assert.IsTrue(Shows(byTool));
            Assert.AreEqual(byHand.Context, byTool.Context);
    });
}
