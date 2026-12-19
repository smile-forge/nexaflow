using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Assistant.ShellAi;

/// <summary>
/// Closes the tab the user is on — the page the assistant was asked from — as its close button does, once nothing in it waits to be
/// saved: a page holding unsaved edits (<see cref="IEditedPage"/>) is left open, for them to be saved first or the user to choose.
/// </summary>
/// <param name="page">The page the assistant was asked from; null where it was asked from none.</param>
public sealed class ClosePageTool(IShellServices shell, IPageViewModel? page) : IClientTool
{
    public string Name => "close_page";
    public string Description => "Close the tab the user is on, as its close button does, once its edits are saved: a page holding edits not saved "
                               + "yet is left open, so save them first (save_file, save_picture) or let the user close it and choose.";
    public IReadOnlyList<ClientToolParameter> Parameters => [];
    public ToolSafety Safety => ToolSafety.SafeOperation;
    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        if (page is null) return ToolResult.Error("no page", "The user is on no page to close.");
        var result = ToolResult.Error("not open", "That page is not open any more.");
        await shell.RunOnUiAsync(() =>
        {
            if (shell.GetOpenTabs().FirstOrDefault(tab => ReferenceEquals(tab.ViewModel, page)) is not { } open) return;
            if (page is IEditedPage { HoldsUnsavedEdits: true })
            {
                result = ToolResult.Error("edits not saved", $"'{open.Title}' holds edits not saved yet: save them first, or let the user close it and choose.");
                return;
            }
            shell.CloseTab(open);
            result = shell.GetOpenTabs().Contains(open)
                ? ToolResult.Error("not closed", $"'{open.Title}' is still open: the user can close it.")
                : ToolResult.Ok($"closed {open.Title}", $"Closed '{open.Title}'.");
        });
        return result;
    }
}
