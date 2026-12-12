using System.Text.Json.Nodes;

namespace Nexaflow.Tests.Agent;

/// <summary>What the page suites share of a test: a page opened to work on, and a run that is one call of one tool.</summary>
internal static class AgentTest
{
    /// <summary>Opens the page of <paramref name="sample"/> on the suite's UI thread, runs <paramref name="body"/> on it, and closes it.</summary>
    public static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => UiTurns.OnUi(async () =>
    {
        using var page = await OpenedPage.OpenAsync(sample);
        await body(page);
    });

    /// <summary>The page asked to do one thing: the model calls <paramref name="tool"/> with <paramref name="arguments"/>.</summary>
    public static Task<PageAgentRun> CalledAsync(this OpenedPage page, string tool, JsonObject? arguments = null, bool seesPictures = false,
                                                 RecordingApprover? approver = null) =>
        page.AskAsync($"Use {tool}.", ModelPlays.Calling(new ScriptedToolCall(tool, arguments)), seesPictures, approver);

    /// <summary>The run was the two steps a call takes — the call, then the model told what it answered — and the tool was one the model was offered.</summary>
    public static void AssertCalledOnce(this PageAgentRun run, string tool)
    {
        Assert.AreEqual(2, run.Steps, "the model calls the tool, then is told what it answered");
        StringAssert.Contains(run.Instructions(0), tool, $"{tool} was not among the tools the model was offered");
        Assert.AreEqual("Done.", run.Response?.Text);
    }

    /// <summary>The model, having called <paramref name="tool"/> all the same, was told there is no such tool: it was not among those it was offered.</summary>
    public static void AssertNotOffered(this PageAgentRun run, string tool) =>
        StringAssert.Contains(run.AnswerToStep(0), $"There is no client tool named '{tool}'", $"{tool} is offered to a model that cannot use it");

    /// <summary>The person who lets a high-risk page's contents go to the model and says no to what a tool then asks to do.</summary>
    public static RecordingApprover Declining() => new() { BatchResult = false, ContextReleaseResult = true };

    /// <summary>The person who will not let the page's contents leave the machine: asked once, and the model is sent nothing.</summary>
    public static async Task AssertNothingLeavesUnreleasedAsync(this OpenedPage page)
    {
        var model = ModelPlays.Answering("Done.");
        var run   = await page.AskAsync("What is here?", model, approver: new RecordingApprover());

        Assert.AreEqual(1, run.Approver.ContextReleaseRequests.Count, "the person is asked before a high-risk page is read by a model elsewhere");
        Assert.AreEqual(0, run.Steps, "what was not released was not sent");
    }
}

