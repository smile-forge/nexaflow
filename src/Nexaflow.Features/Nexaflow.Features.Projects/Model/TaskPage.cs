using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Features.Projects.Model;

/// <summary>
/// What a run has before it: the project's page and its folder's, as one page, with the task said first. Nothing draws it, so a tool
/// that means the screen is left out; and it reaches the disk only within the project's folder.
/// </summary>
internal sealed class TaskPage(AgentTask task, string projectDir, IReadOnlyList<IPageViewModel> pages) : IPageViewModel, IFilePageSource
{
    private readonly IFilePageSource? _files = pages.OfType<IFilePageSource>().FirstOrDefault();

    public string GetContext() => string.Join("\n\n", pages.Select(page => page.GetContext()).Prepend(
        $"""
        You are working by yourself on a task the user set for this project, '{task.Title}'. They are not here and will read what you did later.
        - Work only in the project's folder. You may do these without asking: {Allowed()}. Anything else that asks first waits until the user answers, which may take hours, so leave it until last and find another way where there is one.
        - Do not propose a plan to approve and do not ask questions in your replies: use the tools, and decide what you reasonably can.
        - You have {task.Minutes} minutes and {task.Steps} steps.
        - A reply without a tool call ends the task. Make it your report: what you did, what you found, what is left undone and why.
        """));

    private string Allowed() => task.May.Count == 0 ? "reading, and adding notes to the project's memory"
        : "reading, adding notes to the project's memory, " + string.Join(", ", task.May.Order().Select(may => may switch
        {
            TaskPermission.Backlog => "adding and changing backlog items and completion criteria",
            TaskPermission.Plans   => "writing draft plans",
            _                      => "creating, changing, copying, moving and renaming files",
        }));

    public IReadOnlyList<IClientTool> GetClientTools() =>
        [.. pages.SelectMany(page => page.GetClientTools()).Where(tool => !tool.OnScreenOnly).DistinctBy(tool => tool.Name, StringComparer.OrdinalIgnoreCase)];

    public string? GetSecurityContext() => projectDir;
    public ContextGrant GetContextGrant() => ContextGrant.OfFolder(projectDir);

    public bool OffersFilePages => _files is { OffersFilePages: true };

    public Task<FilePageAnswer> PageForFileAsync(string file, CancellationToken ct) =>
        _files?.PageForFileAsync(file, ct) ?? Task.FromResult(FilePageAnswer.Refused("The project's folder cannot be read."));
}
