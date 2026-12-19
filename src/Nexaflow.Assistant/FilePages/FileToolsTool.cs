using System.Text;
using System.Text.Json.Nodes;

using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Assistant.FilePages;

/// <summary>
/// Lists the tools of a file's own page, the page a double-click opens it in, as a tab of it would offer them: for a file in a
/// folder the user has open. They are used on the file with <see cref="UseFileToolTool"/>.
/// </summary>
internal sealed class FileToolsTool(RunPages pages) : IClientTool
{
    public string Name => "file_tools";

    public string Description =>
        "Lists the tools of a file's own page, the page a double-click opens it in, exactly as a tab of it offers them, for a file " +
        "in the folder open here or under it. Use one on the file with use_file_tool, without the user opening a tab for it.";

    public IReadOnlyList<ClientToolParameter> Parameters => [new("file", "The file: its name as get_file_list gives it, or its full path.")];

    public ToolSafety Safety => ToolSafety.SafeOperation;

    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        if (ToolArgs.Str(arguments, "file", "path", "name") is not { Length: > 0 } file)
            return ToolResult.Error("no file named", "Name the file in 'file'.");

        var (page, refusal) = await pages.PageOfAsync(file, ct);
        if (page is null) return ToolResult.Error("no page", refusal);

        var tools = pages.ToolsOf(page);
        if (tools.Count == 0)
            return ToolResult.Ok($"no tools for {page.Name}", $"'{page.Name}' opens in a {page.Page.PageKind} page, which offers no tools.");

        var text = new StringBuilder($"'{page.Name}' opens in a {page.Page.PageKind} page. Its tools, used on it with use_file_tool:");
        foreach (var tool in tools)
        {
            text.Append("\n- ").Append(tool.Name);
            if (tool.Safety == ToolSafety.RequiresApproval) text.Append(" (asks the user first)");
            text.Append(": ").Append(tool.Description);
            foreach (var parameter in tool.Parameters)
            {
                text.Append("\n    ").Append(parameter.Name).Append(" (").Append(parameter.Type)
                    .Append(parameter.Required ? ", required" : ", optional").Append("): ").Append(parameter.Description);
                if (parameter.Choices is { Count: > 0 } choices) text.Append(" One of: ").Append(string.Join(", ", choices)).Append('.');
            }
        }
        return ToolResult.Ok($"{tools.Count} tools for {page.Name}", text.ToString());
    }
}
