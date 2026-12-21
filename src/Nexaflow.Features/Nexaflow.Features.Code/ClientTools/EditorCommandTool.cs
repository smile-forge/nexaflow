using Nexaflow.Features.Code.Commands;
using Nexaflow.Features.Code.ViewModels;
using Nexaflow.Features.Common.ClientTools;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;

namespace Nexaflow.Features.Code.ClientTools;

/// <summary>
/// Runs one of the editor's text commands — the footer's Lines (sort, remove duplicates, convert line endings), and the floating panel's
/// Checksum, Encode and Decode — over the live document and what the user has picked out of it, as the menus do. A command that rewrites
/// the document is put to the user first; one that only reads it, a checksum, is not, and its answer goes to the model rather than the clipboard.
/// </summary>
internal sealed class EditorCommandTool(CodeViewModel vm) : IClientTool
{
    public string Name => "run_editor_command";

    public string Description =>
        "Run one of the editor's text commands over the document, or over what the user has selected where it says so: " +
        string.Join("; ", vm.OfferedCommands.Select(command => $"\"{command.Name}\"" + (command.Scope == TextEditScope.Selection ? " (the selection)" : ""))) + ".";

    public IReadOnlyList<ClientToolParameter> Parameters { get; } = [ new ClientToolParameter("command", "The command, by the name given.") ];

    public ToolSafety Safety => ToolSafety.RequiresApproval;

    public bool Parallelizable => false;

    public bool OnScreenOnly => true;

    public ToolSafety SafetyOf(JsonObject arguments) =>
        Named(arguments) is { IsDestructive: false } ? ToolSafety.SafeOperation : ToolSafety.RequiresApproval;

    public Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        if (Named(arguments) is not { } command)
            return Task.FromResult(ToolResult.Error($"Unknown command. The commands are: {string.Join("; ", vm.OfferedCommands.Select(each => each.Name))}."));

        var said = new List<string>();
        var errors = new List<string>();
        var ran = vm.ExecuteEditorCommand(command, (label, value) => said.Add($"{label}: {value}"), errors.Add);

        if (errors.Count > 0) return Task.FromResult(ToolResult.Error(string.Join(" ", errors)));
        if (!ran) return Task.FromResult(ToolResult.Error("This file is too large to run a command over."));
        return Task.FromResult(ToolResult.Ok(command.Name, said.Count > 0 ? string.Join("\n", said) : $"Ran \"{command.Name}\". Unsaved — call save_file to persist."));
    }

    private ITextEditorCommand? Named(JsonObject arguments)
    {
        var asked = ToolArgs.Str(arguments, "command", "name");
        return vm.OfferedCommands.FirstOrDefault(command => string.Equals(command.Name, asked, System.StringComparison.OrdinalIgnoreCase));
    }
}
