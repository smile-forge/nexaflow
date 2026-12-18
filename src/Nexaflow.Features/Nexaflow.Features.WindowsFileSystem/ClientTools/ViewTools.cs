using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;

namespace Nexaflow.Features.WindowsFileSystem.ClientTools;

// The tools that change how the user's list is shown, as its toggles and a stack's arrow do: they touch no file, so they run
// without asking, and each switches on the UI thread, where the list lives.

/// <summary>Arranges the user's list by Smart, or lists it plainly — the sparkle above the actions.</summary>
public sealed class SetSmartArrangementTool(FileSystemModel model) : IClientTool
{
    public string Name => "set_smart_arrangement";
    public string Description =>
        "Turn Smart on or off in the user's file list. On, the folder is grouped under headings that suit the kind of place it is "
        + "and when things were last touched, and five or more files named alike (IMG_0001.jpg, IMG_0002.jpg…) stand as one stack; "
        + "off, it is listed folders first, by name. Changes only what the user sees, for every browser tab.";
    public IReadOnlyList<ClientToolParameter> Parameters =>
    [
        new("on", "true to arrange the list with Smart, false to list it plainly.", Type: "boolean"),
    ];
    public ToolSafety Safety => ToolSafety.SafeOperation;
    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        if (!arguments.ContainsKey("on")) return ToolResult.Error("Say 'on': true or false.");
        var on = ToolArgs.Bool(arguments, "on");
        await model.Shell.RunOnUiAsync(() => model.UseSmart(on));
        return on
            ? ToolResult.Ok("Smart on", "The user's list is arranged by Smart, under headings, with files named alike stacked.")
            : ToolResult.Ok("Smart off", "The user's list is listed folders first, by name.");
    }
}

/// <summary>Lists hidden and system files in the user's list, or leaves them out — the eye above the actions.</summary>
public sealed class SetHiddenFilesTool(FileSystemModel model) : IClientTool
{
    public string Name => "set_hidden_files";
    public string Description =>
        "Show or leave out hidden and system files in the user's file list and folder tree. Left out, they are counted under "
        + "the list. Changes only what the user sees, for every browser tab.";
    public IReadOnlyList<ClientToolParameter> Parameters =>
    [
        new("show", "true to list hidden and system files, false to leave them out.", Type: "boolean"),
    ];
    public ToolSafety Safety => ToolSafety.SafeOperation;
    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        if (!arguments.ContainsKey("show")) return ToolResult.Error("Say 'show': true or false.");
        var show = ToolArgs.Bool(arguments, "show");
        await model.Shell.RunOnUiAsync(() => model.UseHiddenFiles(show));
        return show
            ? ToolResult.Ok("hidden files shown", "The user's list shows hidden and system files.")
            : ToolResult.Ok("hidden files left out", "The user's list leaves hidden and system files out, and counts them.");
    }
}

/// <summary>Opens a stack of files named alike in the user's list, its files beneath it, or shuts it — a stack's arrow.</summary>
public sealed class SetStackOpenTool(FileSystemModel model) : IClientTool
{
    public string Name => "set_stack_open";
    public string Description =>
        "Open or shut one of the stacks Smart makes of files named alike in the user's list, named by any file in it. Open, its "
        + "files are listed beneath it (and its heading opened); shut, they are gathered back into the one row.";
    public IReadOnlyList<ClientToolParameter> Parameters =>
    [
        new("name", "The name of any file in the stack, such as IMG_0001.jpg."),
        new("open", "true to open the stack, false to shut it.", Type: "boolean"),
    ];
    public ToolSafety Safety => ToolSafety.SafeOperation;
    public bool Parallelizable => false;

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var name = ToolArgs.Str(arguments, "name", "file");
        if (string.IsNullOrWhiteSpace(name)) return ToolResult.Error("Name a file in the stack.");
        if (!arguments.ContainsKey("open")) return ToolResult.Error("Say 'open': true or false.");
        var open = ToolArgs.Bool(arguments, "open");

        return await model.Shell.RunOnUiAsync(() => Task.FromResult(Switch(name.Trim(), open)));
    }

    private ToolResult Switch(string name, bool open)
    {
        if (!model.Listing.IsArranged)
            return ToolResult.Error("The list is not arranged by Smart here, so it has no stacks: set_smart_arrangement turns Smart on.");

        var stacks = ViewTools.StacksOf(model.Listing);
        var stack  = stacks.FirstOrDefault(each => each.Members.Any(member => string.Equals(member.Name, name, StringComparison.OrdinalIgnoreCase)));
        if (stack is null)
            return ToolResult.Error(stacks.Count == 0
                ? "The list has no stacks here."
                : $"No stack holds '{name}'. The stacks start with: {string.Join(", ", stacks.Select(each => each.Members[0].Name))}.");

        var span = $"{stack.Members[0].Name} to {stack.Members[^1].Name}";
        if (open)
        {
            model.Listing.Unfold(stack.Members[0]);
            return ToolResult.Ok($"opened {span}", $"The stack of {stack.Members.Count} files, {span}, is open in the user's list.");
        }
        if (stack.IsExpanded) model.Listing.ToggleStack(stack);
        return ToolResult.Ok($"shut {span}", $"The stack of {stack.Members.Count} files, {span}, is shut in the user's list.");
    }
}

/// <summary>What the view tools share.</summary>
internal static class ViewTools
{
    /// <summary>The stacks of an arranged list, under every heading, open or shut.</summary>
    public static IReadOnlyList<FilePaneStack> StacksOf(FilePaneListing listing) =>
    [
        .. listing.Shown
            .SelectMany(row => row is FilePaneSection section ? section.Rows : row is FilePaneItem item ? [item] : [])
            .OfType<FilePaneStack>()
            .Distinct(),
    ];
}
