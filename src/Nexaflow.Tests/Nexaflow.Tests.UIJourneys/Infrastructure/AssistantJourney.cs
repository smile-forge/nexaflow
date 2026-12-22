using System.IO;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.UIJourneys.Infrastructure;

/// <summary>
/// A journey through what the assistant does, its models' answers written in advance: the app's own OpenAI provider, pointed by its base
/// URL at a <see cref="ScriptedModelServer"/> in this process. The assistant is all real — the bar, the agent's loop, its tools, what it
/// sends — and only the model is not, so what it says, and for how long it goes on saying it, is the journey's to choose.
/// </summary>
public abstract class AssistantJourney : OptionsOverlayJourney
{
    /// <summary>The model that answers, plans and works on documents.</summary>
    protected const string Chat = "scripted-chat";

    /// <summary>The model asked which handler or tools a request wants; it says none unless a journey has it say otherwise.</summary>
    protected const string Weigh = "scripted-weigh";

    /// <summary>The models' answers, and everything they were asked.</summary>
    protected ScriptedModelServer Model { get; private set; } = null!;

    /// <summary>Whether the workspace starts with the models assigned; a journey that assigns them itself says no.</summary>
    protected virtual bool ModelsAssigned => true;

    protected override void SeedConfig(string configDir)
    {
        Model = new ScriptedModelServer(Chat, Weigh);
        Model.Answer(request => request.Model == Weigh, _ => ScriptedReply.Says("0"));
        if (!ModelsAssigned)
        {
            Seed(configDir, "ai-abilities", """{ "LocalSeeded": true, "Columns": [], "Assignments": {} }""");
            return;
        }

        // The key is what makes the provider count as set up; nothing reads it.
        Seed(configDir, "openai", JsonSerializer.Serialize(new { ApiKey = "scripted", BaseUrl = Model.Url }));
        Seed(configDir, "ai-abilities", $$"""
            {
              "LocalSeeded": true,
              "Columns": [
                { "Id": "chat",  "ProviderName": "OpenAI", "Model": "{{Chat}}",  "Kind": "Language", "AssemblyFileName": "Nexaflow.Providers.OpenAI.dll" },
                { "Id": "weigh", "ProviderName": "OpenAI", "Model": "{{Weigh}}", "Kind": "Language", "AssemblyFileName": "Nexaflow.Providers.OpenAI.dll" }
              ],
              "Assignments": {
                "GeneralIntelligence": [ "chat" ],
                "Documents":           [ "chat" ],
                "Disambiguation":      [ "weigh" ]
              }
            }
            """);

        // As an older version than any the app ships, which it brings up to date as it loads. LocalSeeded keeps the app's first-run setup
        // from giving a model this machine's store holds a job of its own.
        static void Seed(string configDir, string name, string json)
        {
            var folder = Path.Combine(configDir, "Contexts", "Default", name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "config_0.0.0.1.json"), json);
        }
    }

    [TestCleanup]
    public void StopModel() => Model?.Dispose();

    /// <summary>The answering model says <paramref name="reply"/> to what the user asks in words holding <paramref name="asked"/> — not the
    /// model that weighs who should answer, which is given the same words.</summary>
    protected void ChatSays(string asked, ScriptedReply reply)
        => Model.Answer(request => request.Model == Chat && request.LastRole == "user" && request.LastSaid.Contains(asked, StringComparison.Ordinal), _ => reply);

    /// <summary>What the answering model was asked, oldest first.</summary>
    protected List<ModelRequest> ChatAsked => [.. Model.Asked.Where(request => request.Model == Chat)];

    /// <summary>What the bar's line says: a reply, or what is asked of the user.</summary>
    protected string BarSays() => WaitForId("AiBar_Reply", 1)?.Name ?? "";

    protected bool BarComesToSay(string text, int seconds = 20)
        => WaitForFs(() => BarSays().Contains(text, StringComparison.Ordinal), Affordable(seconds));

    /// <summary>What the assistant's status dot tells a screen reader, as its tooltip tells everyone.</summary>
    protected string Status() => WaitForId("AiBar_StatusDot", 1)?.Properties.ItemStatus.ValueOrDefault ?? "";

    /// <summary>The text a surface inside the element <paramref name="automationId"/> names shows, every surface's together.</summary>
    protected string SurfaceText(string automationId)
        => WaitForId(automationId, 2) is { } holder ? SurfaceText(holder) : "";

    protected static string SurfaceText(AutomationElement holder)
        => string.Join("\n", holder.FindAllDescendants().Prepend(holder).Where(element => element.Patterns.Text.IsSupported)
                                   .Select(element => element.Patterns.Text.Pattern.DocumentRange.GetText(-1)));

    /// <summary>Whether a line of text on screen holds <paramref name="text"/> within <paramref name="seconds"/>.</summary>
    protected bool TextShows(string text, int seconds = 5) => WaitForFs(() =>
        MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Text)).Any(line => line.Name?.Contains(text, StringComparison.Ordinal) == true), seconds);
}
