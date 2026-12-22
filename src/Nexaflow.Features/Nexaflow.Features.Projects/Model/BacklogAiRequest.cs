using Nexaflow.Features.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// What Task to AI and Plan with AI hand the assistant for one backlog item: a new conversation titled for the item with
/// the project's folder pinned to it as context, and the first message, sent as the conversation opens.
/// </summary>
/// <param name="Conversation">The conversation to save and open.</param>
/// <param name="Prompt">Its first message.</param>
public sealed record BacklogAiRequest(ConversationRecord Conversation, string Prompt)
{
    /// <summary>The request for one item: to carry it out, or with <paramref name="plan"/> to plan how to.</summary>
    public static BacklogAiRequest For(bool plan, ConversationOrigin origin, string projectName, string projectPath,
                                       string itemTitle, string statusLabel, string itemDescription)
    {
        var lead = plan
            ? "Let's plan how to approach the following backlog task. Ask any clarifying questions, then propose a plan. "
            + "Once I am happy with it, save it to the project with write_plan, naming this item."
            : "Please carry out the following backlog task.";

        var prompt =
            $"{lead}\n\n" +
            $"Project: {projectName}\n" +
            $"Backlog item: {itemTitle}\n" +
            $"Status: {statusLabel}\n" +
            (string.IsNullOrWhiteSpace(itemDescription) ? string.Empty : $"\nDetails:\n{itemDescription}\n") +
            "\nThe project and its folder are attached as context. Look in the project's memory with recall before you start, read its files as needed, "
            + "and use remember for what is decided or learnt that later conversations should know.";

        var conversation = new ConversationRecord
        {
            Origin = origin,
            Title = plan
                ? Str.Format("Projects.Detail.PlanConversationFormat", itemTitle)
                : Str.Format("Projects.Detail.TaskConversationFormat", itemTitle),
            Context =
            [
                new ContextRef { PageKind = "ProjectDetail", PageParams = new() { ["path"] = projectPath } },   // its memory, backlog and rules
                new ContextRef
                {
                    PageKind   = "FileSystem",
                    PageParams = new() { ["mode"] = "path", ["path"] = projectPath, ["label"] = projectName },
                },
            ],
        };

        return new BacklogAiRequest(conversation, prompt);
    }
}
