using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsFileSystem.ClientTools;

/// <summary>
/// Runs one of the actions the strip beside the user's list offers, as pressing its tile does — so a person talking to the assistant,
/// looking at the strip, can ask for any tile by the name they see. The files it is run on are chosen in the user's list first, so
/// they see what it acts on. What deletes, or starts a program, is asked first (in a voice conversation, said first); the rest runs.
/// </summary>
public sealed class RunFileActionTool(FileSystemModel model) : IClientTool
{
    public string Name => "run_file_action";
    public string Description =>
        "Run one of the actions the strip beside the user's file list offers, as pressing its tile does — the app's own (Copy path, "
        + "Zip It, Open With…), what Windows offers for a file (its Open, Edit, Print…) and the user's own apps — named as the page "
        + "says the strip offers them. It runs on the files or folders named, which are chosen in the user's list first; named none, "
        + "on what the user has chosen, or with nothing chosen, on the open folder itself.";
    public IReadOnlyList<ClientToolParameter> Parameters =>
    [
        new("action", "The action as the strip names it, such as Copy path."),
        new("names", "Files or folders in the open folder to run it on. Leave out for what the user has chosen.",
            Required: false, Type: "array", ItemType: "string"),
    ];

    /// <summary>Asked unless the call names an action the strip offers that neither deletes nor starts a program (<see cref="SafetyOf"/>).</summary>
    public ToolSafety Safety => ToolSafety.RequiresApproval;
    public bool Parallelizable => false;

    /// <summary>What it runs on is what the user has in front of them: the list they see, and what they chose in it.</summary>
    public bool OnScreenOnly => true;

    /// <summary>Runs at once when the strip offers the action named and it neither deletes nor starts a program; asked otherwise — an
    /// action the strip does not offer now is judged when it is run, so it is asked too.</summary>
    public ToolSafety SafetyOf(JsonObject arguments)
        => model.Actions.Offered?.Actions.FirstOrDefault(action => IsNamed(action, ToolArgs.Str(arguments, "action"))) is { } known
           && !Consequential(known)
            ? ToolSafety.SafeOperation
            : ToolSafety.RequiresApproval;

    public ToolCallAnnouncement? Announce(JsonObject arguments)
    {
        var asked = ToolArgs.Str(arguments, "action")?.Trim();
        if (string.IsNullOrEmpty(asked)) return null;
        var names  = NamesIn(arguments);
        var target = names.Count > 0 ? string.Join(", ", names)
                   : model.Selection.Count > 0 ? string.Join(", ", model.Selection.Take(5).Select(entry => entry.Name))
                   : Str.Get("WindowsFileSystem.Announce.OpenFolderTarget");
        return new(asked, target, Str.Format("WindowsFileSystem.Announce.RunningFormat", asked),
                   Str.Format("WindowsFileSystem.Announce.RanFormat", asked), Str.Get("WindowsFileSystem.Announce.NothingChanged"));
    }

    public async Task<ToolResult> InvokeAsync(JsonObject arguments, CancellationToken ct)
    {
        var asked = ToolArgs.Str(arguments, "action")?.Trim();
        if (string.IsNullOrEmpty(asked)) return ToolResult.Error("Name the action, as the strip names it.");
        // Judged before the strip is worked out afresh for the files named: what the user was, or was not, asked.
        var judged = SafetyOf(arguments);
        var names  = NamesIn(arguments);
        return await model.Shell.RunOnUiAsync(() => RunAsync(asked, names, judged, ct));
    }

    private async Task<ToolResult> RunAsync(string asked, IReadOnlyList<string> names, ToolSafety judged, CancellationToken ct)
    {
        var chosen = model.Selection;
        if (names.Count > 0)
        {
            var rows = new List<FilePaneItem>(names.Count);
            foreach (var name in names)
            {
                if (!FsTool.TryResolve(model, name, out var full, out var error)) return ToolResult.Error(error);
                var comparison = model.Vfs.GetNameComparison(full);
                if (model.Listing.Entries.FirstOrDefault(entry => string.Equals(entry.Path, full, comparison)) is not { } row)
                    return ToolResult.Error($"'{name}' is not listed in the open folder.");
                rows.Add(row);
            }
            model.Selection = chosen = rows;
        }

        var offered = await model.Actions.ForStripAsync(chosen);
        if (offered.Actions.FirstOrDefault(action => IsNamed(action, asked)) is not { } chosenAction)
            return ToolResult.Error(offered.Actions.Count == 0
                ? "The strip offers nothing for that."
                : $"The strip offers no '{asked}' for that. It offers: {string.Join(", ", offered.Actions.Select(action => action.DisplayName))}.");
        if (judged == ToolSafety.SafeOperation && Consequential(chosenAction))
            return ToolResult.Error($"'{chosenAction.DisplayName}' is asked of the user first: call again, and they are asked.");

        bool ran;
        try
        {
            ran = offered.Targets.Count == 1
                ? await chosenAction.PerformActionAsync(offered.Targets[0], ct)
                : await chosenAction.PerformActionAsync(offered.Targets, ct);
        }
        catch (Exception ex) when (ex is FileOperationException or LocationException)
        {
            return ToolResult.Error($"{chosenAction.DisplayName} failed: {ex.Message}");
        }

        var on = Described(offered.Targets);
        if (!ran)
            return ToolResult.Ok($"{chosenAction.DisplayName} not run now",
                $"'{chosenAction.DisplayName}' did not run now on {on}: it is waiting on the user (a prompt or a window on screen), or could not run.");

        model.NotePerformed(chosenAction, offered.Targets);
        if (chosenAction.RequiresRefresh) model.Navigation.Refresh();
        return ToolResult.Ok($"ran {chosenAction.DisplayName}", $"Ran '{chosenAction.DisplayName}' on {on}.");
    }

    /// <summary>What deletes, or starts a program — a Windows handler, the user's own app — rather than doing the app's own work.</summary>
    private static bool Consequential(IFileAction action) => action.IsDestructive || action is ShellVerbAction or CustomAction;

    private static bool IsNamed(IFileAction action, string? asked)
        => !string.IsNullOrWhiteSpace(asked) && string.Equals(action.DisplayName, asked.Trim(), StringComparison.CurrentCultureIgnoreCase);

    private string Described(IReadOnlyList<string> targets)
        => targets.Count == 1 ? $"'{model.Vfs.GetDisplayName(targets[0])}'" : $"{targets.Count} items";

    /// <summary>The names given, as a list or as one text of names separated by commas.</summary>
    private static IReadOnlyList<string> NamesIn(JsonObject arguments) => arguments["names"] switch
    {
        JsonArray list => [.. list.Select(item => item is JsonValue value && value.TryGetValue(out string? text) ? text.Trim() : null)
                                  .OfType<string>().Where(text => text.Length > 0)],
        JsonValue one when one.TryGetValue(out string? text) => text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries),
        _ => [],
    };
}
