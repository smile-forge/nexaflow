using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.WindowsApps.Models;

namespace Nexaflow.Features.WindowsApps.ViewModels;

/// <summary>
/// What the installed-apps page's row menu and Advanced options pane do, for the assistant: uninstall, modify, remove a leftover record,
/// repair, reset, terminate, move, remove an add-on and set the background mode — each asked of the person first — and open and
/// close the pane. They run the same operations the buttons do and leave the page as the buttons do: a Store app's operation opens its
/// pane. An application is named, and a name that fits more than one program is refused rather than guessed at.
/// </summary>
public sealed partial class WindowsAppsViewModel
{
    private const string NameParameter = "The application's name: exactly, or a part of it that fits one application only.";

    private IReadOnlyList<IClientTool> ActionClientTools() =>
    [
        new DelegateClientTool(
            "uninstall_application",
            "Uninstall one installed application, as the row menu's Uninstall does, and list what is installed afterwards. A Win32 program runs its own uninstaller, which may show its own windows. Needs the person's approval.",
            [new ClientToolParameter("name", NameParameter)],
            ToolSafety.RequiresApproval,
            async (args, _) => Resolve(args, storeOnly: false, out var refusal) is not { } item
                ? refusal!
                : Outcome(await UninstallNowAsync(item), $"Uninstalled {item.Name}")),

        new DelegateClientTool(
            "modify_application",
            "Reopen a Win32 program's own installer in maintenance mode, as the row menu's Modify does, so features can be added or removed there. It returns once the installer has started; nothing is changed until the person chooses in the installer. Needs the person's approval.",
            [new ClientToolParameter("name", NameParameter)],
            ToolSafety.RequiresApproval,
            (args, _) =>
            {
                if (Resolve(args, storeOnly: false, out var refusal) is not { } item) return Task.FromResult(refusal!);
                if (!item.CanModify)
                    return Task.FromResult(ToolResult.Error($"{item.Name} cannot be modified", $"{item.Name} cannot be modified: only a Win32 program that registered a maintenance installer, and did not forbid changes, has one to reopen."));

                StartModify(item);
                return Task.FromResult(ToolResult.Ok($"Started the installer of {item.Name}", $"The installer of {item.Name} has been started; what it changes is for the person to choose there."));
            }),

        new DelegateClientTool(
            "remove_application_record",
            "Take a leftover entry out of the list, as the row menu's Remove from list does: a Win32 program whose folder and uninstaller are both gone, so nothing can uninstall it. Needs the person's approval.",
            [new ClientToolParameter("name", NameParameter)],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                if (Resolve(args, storeOnly: false, out var refusal) is not { } item) return refusal!;
                return item.IsOrphaned
                    ? Outcome(await DeleteRecordNowAsync(item), $"Removed the record of {item.Name}")
                    : ToolResult.Error($"{item.Name} is not a leftover", $"{item.Name} is not a leftover: only an entry whose program is gone, with no folder and no working uninstaller, can be removed from the list; uninstall the others.");
            }),

        new DelegateClientTool(
            "show_application_advanced_options",
            "Open a Store app's Advanced options pane, as the row menu's Advanced options does, and read it back: the background mode, the drives it could move to, its add-ons found afresh, and what the last operation said. With section 'move' the Move card is called out, as the menu's Move does.",
            [new ClientToolParameter("name", NameParameter), new ClientToolParameter("section", "Optional: 'move' to call out the Move card.", Required: false)],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                if (Resolve(args, storeOnly: true, out var refusal) is not { } item) return refusal!;
                var section = ToolArgs.Str(args, "section")?.Trim();
                if (!string.IsNullOrEmpty(section) && !section.Equals("move", StringComparison.OrdinalIgnoreCase))
                    return ToolResult.Error($"Unknown section '{section}'", "The only section is 'move'.");

                var pane = await PaneForAsync(item, forMove: !string.IsNullOrEmpty(section), rescan: true);
                return ToolResult.Ok($"Advanced options of {item.Name}", Readout(pane));
            }),

        new DelegateClientTool(
            "close_application_advanced_options",
            "Close the Advanced options pane, as its close button does.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                if (AdvancedOptions is not { } pane) return Task.FromResult(ToolResult.Ok("No pane open", "The Advanced options pane is not open."));
                var name = pane.Item.Name;
                CloseAdvancedOptions();
                return Task.FromResult(ToolResult.Ok($"Closed Advanced options of {name}", $"Closed the Advanced options pane of {name}."));
            }),

        new DelegateClientTool(
            "repair_application",
            "Repair a Store app, as its Advanced options' Repair does: it is registered again from its own manifest, and the data it saved is kept. Needs the person's approval.",
            [new ClientToolParameter("name", NameParameter)],
            ToolSafety.RequiresApproval,
            async (args, _) => Resolve(args, storeOnly: true, out var refusal) is not { } item
                ? refusal!
                : Outcome(await (await PaneForAsync(item, forMove: false, rescan: false)).RepairNowAsync(), $"Repaired {item.Name}")),

        new DelegateClientTool(
            "reset_application",
            "Reset a Store app, as its Advanced options' Reset does: its processes are stopped, everything it saved is deleted and it is registered again, so it starts as if newly installed. The data cannot be got back. Needs the person's approval.",
            [new ClientToolParameter("name", NameParameter)],
            ToolSafety.RequiresApproval,
            async (args, _) => Resolve(args, storeOnly: true, out var refusal) is not { } item
                ? refusal!
                : Outcome(await (await PaneForAsync(item, forMove: false, rescan: false)).ResetNowAsync(), $"Reset {item.Name}")),

        new DelegateClientTool(
            "terminate_application",
            "Stop a Store app's running processes, as its Advanced options' Terminate does, and say how many were stopped. Anything it had not saved is lost. Needs the person's approval.",
            [new ClientToolParameter("name", NameParameter)],
            ToolSafety.RequiresApproval,
            async (args, _) => Resolve(args, storeOnly: true, out var refusal) is not { } item
                ? refusal!
                : Outcome(await (await PaneForAsync(item, forMove: false, rescan: false)).TerminateNowAsync(), $"Terminated {item.Name}")),

        new DelegateClientTool(
            "move_application",
            "Move a Store app to another drive, as its Advanced options' Move does; its identity and data go with it. Name the drive as 'D' or 'D:'; the drives on offer are those show_application_advanced_options lists. Needs the person's approval.",
            [new ClientToolParameter("name", NameParameter), new ClientToolParameter("drive", "The drive to move it to, e.g. 'D:'.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                if (Resolve(args, storeOnly: true, out var refusal) is not { } item) return refusal!;
                var drive = ToolArgs.Str(args, "drive") ?? "";
                if (drive.Trim().Length == 0) return ToolResult.Error("No drive given", "The 'drive' argument is required, e.g. 'D:'.");

                var pane = await PaneForAsync(item, forMove: true, rescan: false);
                if (pane.VolumeFor(drive) is not { } volume)
                    return ToolResult.Error($"No drive '{drive}' to move to", "The drives on offer: " + (pane.Volumes.Count == 0 ? "none." : string.Join(", ", pane.Volumes.Select(v => v.MountPoint.TrimEnd('\\'))) + "."));
                if (pane.IsOn(volume)) return ToolResult.Error($"{item.Name} is already on {drive.Trim().TrimEnd('\\')}", "Moving it to the drive it is on would change nothing.");

                return Outcome(await pane.MoveToDriveAsync(volume), $"Moved {item.Name}");
            }),

        new DelegateClientTool(
            "remove_application_addon",
            "Remove one add-on of a Store app, as its Advanced options' add-on Remove does; the app stays installed. The add-ons are those show_application_advanced_options lists. Needs the person's approval.",
            [new ClientToolParameter("name", NameParameter), new ClientToolParameter("addon", "The add-on's name, exactly or in part.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                if (Resolve(args, storeOnly: true, out var refusal) is not { } item) return refusal!;
                var wanted = ToolArgs.Str(args, "addon")?.Trim() ?? "";
                if (wanted.Length == 0) return ToolResult.Error("No add-on given", "The 'addon' argument is required.");

                var pane = await PaneForAsync(item, forMove: false, rescan: true);
                var exact = pane.AddOns.Where(a => a.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase)).ToList();
                var fits = exact.Count > 0 ? exact : [.. pane.AddOns.Where(a => a.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase))];
                if (fits.Count != 1)
                    return ToolResult.Error(fits.Count == 0 ? $"No add-on '{wanted}'" : $"'{wanted}' is ambiguous",
                        fits.Count == 0
                            ? $"No add-on '{wanted}': {item.Name} has " + (pane.AddOns.Count == 0 ? "no add-ons." : "the add-ons " + string.Join(", ", pane.AddOns.Select(a => a.Name)) + ".")
                            : $"{fits.Count} add-ons match '{wanted}': {string.Join(", ", fits.Select(a => a.Name))}. Name one exactly.");

                return Outcome(await pane.RemoveAddOnNowAsync(fits[0]), $"Removed {fits[0].Name}");
            }),

        new DelegateClientTool(
            "set_application_background_mode",
            "Set whether a Store app may run in the background, as its Advanced options' background dropdown does: 'power_optimized' (Windows decides), 'always' or 'never'. Needs the person's approval.",
            [new ClientToolParameter("name", NameParameter), new ClientToolParameter("mode", "'power_optimized', 'always' or 'never'.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                if (Resolve(args, storeOnly: true, out var refusal) is not { } item) return refusal!;
                var spelled = new string((ToolArgs.Str(args, "mode") ?? "").Where(char.IsLetter).ToArray());
                if (!Enum.TryParse<BackgroundAppMode>(spelled, ignoreCase: true, out var mode))
                    return ToolResult.Error($"Unknown mode '{ToolArgs.Str(args, "mode")}'", "The modes are 'power_optimized', 'always' and 'never'.");

                var pane = await PaneForAsync(item, forMove: false, rescan: false);
                var chosen = pane.ChooseBackgroundMode(mode);
                return Outcome(chosen with { Message = $"{item.Name}: {chosen.Message}" }, $"Set the background mode of {item.Name}");
            }),
    ];

    /// <summary>The application the arguments name — by its full name, or a part of it only one fits — or null with the refusal to hand
    /// back: nothing named, nothing found, several that fit, or (<paramref name="storeOnly"/>) a Win32 program where a Store app is needed.</summary>
    private InstalledAppItem? Resolve(JsonObject args, bool storeOnly, out ToolResult? refusal)
    {
        refusal = null;
        var name = ToolArgs.Str(args, "name", "application")?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            refusal = ToolResult.Error("No name given", "The 'name' argument is required.");
            return null;
        }

        var exact = _apps.Where(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        var fits = exact.Count > 0 ? exact : [.. _apps.Where(a => a.Name.Contains(name, StringComparison.OrdinalIgnoreCase))];
        if (fits.Count == 0)
            refusal = ToolResult.Error($"'{name}' not found", $"No installed application matches '{name}'.");
        else if (fits.Count > 1)
            refusal = ToolResult.Error($"'{name}' is ambiguous", $"{fits.Count} installed applications match '{name}': {string.Join(", ", fits.Select(a => a.Name))}. Name one exactly.");
        else if (storeOnly && !fits[0].IsStore)
            refusal = ToolResult.Error($"{fits[0].Name} is not a Store app", $"{fits[0].Name} is a Win32 program: Advanced options belong to Store apps only.");
        else
            return fits[0];

        return null;
    }

    /// <summary>The Advanced options pane of <paramref name="item"/>, open and loaded: the one already open for it, or a pane opened as the
    /// menu opens it. <paramref name="rescan"/> reads its add-ons again, as the pane's refresh does.</summary>
    private async Task<AppAdvancedOptionsViewModel> PaneForAsync(InstalledAppItem item, bool forMove, bool rescan)
    {
        if (AdvancedOptions is { } open && open.Item.App.PackageFullName == item.App.PackageFullName)
        {
            if (forMove) open.MoveHighlighted = true;
            await open.Loaded;
            if (rescan) await open.ScanAddOnsAsync();
            return open;
        }

        OpenAdvancedOptions(item, forMove);
        var pane = AdvancedOptions!;
        await pane.Loaded;
        return pane;
    }

    private static ToolResult Outcome(AppActionOutcome outcome, string done) =>
        outcome.Success ? ToolResult.Ok(done, outcome.Message) : ToolResult.Error("The operation failed", outcome.Message);

    /// <summary>What the pane shows, in words.</summary>
    private static string Readout(AppAdvancedOptionsViewModel pane)
    {
        var app = pane.Item.App;
        var text = new StringBuilder();
        text.AppendLine($"Advanced options for {app.Name}{(string.IsNullOrEmpty(app.Version) ? "" : $" {app.Version}")}");
        text.AppendLine(pane.SelectedBackgroundMode is { } mode
            ? $"Background: {mode.Label} — {mode.Description}"
            : "Background: not known for this package.");
        text.AppendLine(pane.Volumes.Count == 0
            ? "Drives: none can host apps."
            : "Drives: " + string.Join(", ", pane.Volumes.Select(v => v.MountPoint.TrimEnd('\\') + (pane.IsOn(v) ? " (current)" : ""))));

        if (!pane.AddOnsScanned) text.AppendLine("Add-ons: not scanned yet.");
        else if (pane.AddOns.Count == 0) text.AppendLine("Add-ons: none.");
        else
        {
            text.AppendLine("Add-ons:");
            foreach (var addOn in pane.AddOns) text.AppendLine($"  • {addOn.Name} — {addOn.SizeText}");
        }

        if (!string.IsNullOrEmpty(pane.Status)) text.AppendLine($"Last result: {pane.Status}");
        return text.ToString().TrimEnd();
    }
}
