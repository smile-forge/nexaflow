using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.IO.Terminal;

namespace Nexaflow.Features.Console.ViewModels;

// ── What the assistant reads and sets around the shell ───────────────────────
//
// The variables, the history and the screen the panels and the terminal show; a variable set in the shell, at the scope the editor offers;
// the environment the launch picker asks for; and the environments the Configure panel edits — through that panel's own view-model, so
// its rules (a name that is there and one's own, one environment that stays) hold for the model as for the person. What changes how a
// console starts, or what a shell holds, is approved first.
public sealed partial class ConsoleViewModel
{
    private const string ScopeNames = "session, user, machine";

    private static EnvScope? ScopeNamed(string? name) => (name ?? "session").Trim().ToLowerInvariant() switch
    {
        "" or "session" or "shell" or "live" => EnvScope.Session,
        "user"                               => EnvScope.User,
        "machine"                            => EnvScope.Machine,
        _                                    => null,
    };

    private IEnumerable<IClientTool> ShellTools() =>
    [
        new DelegateClientTool(
            TerminalAssistantText.ListVariablesTool,
            "Lists the variables of this console's shell, as its Environment panel does: NAME=value lines. 'filter' keeps those whose name or value holds that text.",
            [new ClientToolParameter("filter", "Keep only variables whose name or value contains this text (not case-sensitive).", Required: false)],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                var filter = ToolArgs.Str(args, "filter", "query");
                var report = await _shell.RunOnUiAsync(() => Task.FromResult(TerminalAssistantText.VariablesReport([.. EnvVars], filter)));
                return ToolResult.Ok("listed the shell's variables", report);
            }),

        new DelegateClientTool(
            TerminalAssistantText.ListHistoryTool,
            "Lists the commands run in this console, newest first, as its History panel does. run_command runs one again.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                var report = await _shell.RunOnUiAsync(() => Task.FromResult(TerminalAssistantText.HistoryReport([.. CommandHistory])));
                return ToolResult.Ok("listed the command history", report);
            }),

        new DelegateClientTool(
            TerminalAssistantText.ReadScreenTool,
            "Reads what the terminal shows now — the screen of a program that fills it, or the last rows of the shell's — without typing anything.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                var screen = await _shell.RunOnUiAsync(() => Task.FromResult(Display.ScreenText()));
                return ToolResult.Ok("read the terminal's screen", TerminalAssistantText.ScreenReport(screen));
            }),

        new DelegateClientTool(
            TerminalAssistantText.SetVariableTool,
            "Sets a variable, as the Environment panel's editor does. Scope 'session' (the default) types the set command into the running shell, "
          + "so it is refused while a command is running; 'user' writes the Windows user's environment; 'machine' writes the machine's, which Windows asks to allow.",
            [
                new ClientToolParameter("name", "The variable's name."),
                new ClientToolParameter("value", "Its value (empty clears it)."),
                new ClientToolParameter("scope", $"One of: {ScopeNames}. Default session.", Required: false, Choices: ["session", "user", "machine"]),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var name = ToolArgs.Str(args, "name");
                if (name is null) return ToolResult.Error("Give the variable's 'name'.");
                if (ScopeNamed(ToolArgs.Str(args, "scope")) is not { } scope) return ToolResult.Error($"Unknown scope. Use one of: {ScopeNames}.");
                var value = ToolArgs.Raw(args, "value") ?? string.Empty;

                return await _shell.RunOnUiAsync(async () =>
                {
                    if (_session.HasEnded) return ToolResult.Error("The shell has ended, so nothing can be set in it.");
                    if (scope == EnvScope.Session && IsBusy) return ToolResult.Error("A command is running, and a variable set now would be typed into it.");
                    return await SaveEnvVarAsync(scope, name, value)
                        ? ToolResult.Ok($"set {name} ({scope})", $"Set {name} at the {scope} scope.")
                        : ToolResult.Error($"{name} was not set", $"{name} was not set at the {scope} scope; the person was shown why.");
                });
            }),

        new DelegateClientTool(
            "pick_environment",
            "Answers the question the console asks when it opens on a folder: which of the configured environments to open it in. Applies that "
          + "environment's variables and start-up command to the shell. Only while the question is up (the page says so).",
            [
                new ClientToolParameter("name", "The environment's name, as the question lists it."),
                new ClientToolParameter("always_use_here", "true to remember the choice for this folder.", Required: false, Type: "boolean"),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var name   = ToolArgs.Str(args, "name");
                var always = ToolArgs.Bool(args, "always_use_here");
                return await _shell.RunOnUiAsync(() =>
                {
                    if (!EnvPickerVisible) return Task.FromResult(ToolResult.Error("No environment is being asked for."));
                    var options = string.Join(", ", EnvPickerOptions.Select(option => option.Name));
                    if (EnvPickerOptions.FirstOrDefault(option => string.Equals(option.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } chosen)
                        return Task.FromResult(ToolResult.Error($"Unknown environment. Choose one of: {options}."));
                    AlwaysUseHere = always;
                    PickEnvironmentCommand.Execute(chosen);
                    return Task.FromResult(ToolResult.Ok($"opened in {chosen.Name}", $"Applied the {chosen.Name} environment to the shell."));
                });
            }),
    ];

    /// <summary>What the page adds to its context while the launch picker asks: which environments there are to choose.</summary>
    private string PickerContext()
        => EnvPickerVisible
            ? $" The person is being asked which environment to open this console in, for '{_pickerFolder}': " +
              $"{string.Join(", ", EnvPickerOptions.Select(option => option.Name))}. pick_environment answers."
            : string.Empty;

    // ── The environments the Configure panel edits ────────────────────────

    private IEnumerable<IClientTool> EnvironmentConfigTools() =>
    [
        new DelegateClientTool(
            "list_console_environments",
            "Lists the environments consoles can open in — each with its tab title, start-up command and variables — and the folders that "
          + "remember one, as the Configure panel's console section shows them.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) => ToolResult.Ok("listed the console environments", await _shell.RunOnUiAsync(() => Task.FromResult(DescribeEnvironments())))),

        new DelegateClientTool(
            "save_console_environment",
            "Adds a console environment, or changes the one with that name, and saves the configuration. What is not given stays as it is. The "
          + "start-up command runs in every console opened in the environment, so say what it is.",
            [
                new ClientToolParameter("name", "The environment's name; one that does not exist is added."),
                new ClientToolParameter("new_name", "A name to rename it to; the folders that remember it follow.", Required: false),
                new ClientToolParameter("tab_title", "The title of the tabs opened in it.", Required: false),
                new ClientToolParameter("initial_command", "The command run when a console opens (empty for none).", Required: false),
                new ClientToolParameter("variables", "NAME=value pairs, one to a line, laid over the shell when it starts; they replace those it had (empty for none).", Required: false),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var name = ToolArgs.Str(args, "name");
                if (name is null) return ToolResult.Error("Give the environment's 'name'.");
                return await _shell.RunOnUiAsync(() => Task.FromResult(SaveEnvironment(name, args)));
            }),

        new DelegateClientTool(
            "remove_console_environment",
            "Removes a console environment, and the folders that remember it, and saves the configuration. The last one cannot be removed.",
            [new ClientToolParameter("name", "The environment's name.")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var name = ToolArgs.Str(args, "name");
                if (name is null) return ToolResult.Error("Give the environment's 'name'.");
                return await _shell.RunOnUiAsync(() => Task.FromResult(RemoveEnvironment(name)));
            }),

        new DelegateClientTool(
            "set_console_folder_environment",
            "Makes a folder open its consoles in an environment without asking, or — with no 'environment' — makes it ask again. Saves the configuration.",
            [
                new ClientToolParameter("folder", "The folder's path."),
                new ClientToolParameter("environment", "The environment's name; leave out to forget what the folder remembers.", Required: false),
            ],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var folder = ToolArgs.Str(args, "folder", "path");
                if (folder is null) return ToolResult.Error("Give the 'folder'.");
                var environment = ToolArgs.Str(args, "environment", "name");
                return await _shell.RunOnUiAsync(() => Task.FromResult(SetFolderEnvironment(folder, environment)));
            }),
    ];

    private string DescribeEnvironments()
    {
        var text = new StringBuilder($"{_config.Environments.Count} environment(s):\n");
        foreach (var env in _config.Environments)
        {
            text.Append($"- {env.Name}: tab title '{env.TabTitle}', start-up command ")
                .Append(string.IsNullOrWhiteSpace(env.InitialCommand) ? "none" : $"`{env.InitialCommand}`")
                .Append(", variables ")
                .AppendLine(env.EnvOverrides.Count == 0 ? "none" : string.Join("; ", env.EnvOverrides.Select(pair => $"{pair.Key}={pair.Value}")));
        }
        text.AppendLine(_config.FolderBindings.Count == 0 ? "No folder remembers an environment." : "Folders that remember one:");
        foreach (var binding in _config.FolderBindings) text.AppendLine($"- {binding.FolderPath} opens in {binding.EnvName}");
        return text.ToString();
    }

    private ToolResult SaveEnvironment(string name, JsonObject args)
    {
        var editor = new ConsoleEnvironmentsEditorViewModel(_config);
        var row    = editor.Environments.FirstOrDefault(each => string.Equals(each.Name, name, StringComparison.OrdinalIgnoreCase));
        bool added = row is null;
        if (row is null)
        {
            editor.AddCommand.Execute(null);
            row      = editor.Selected!;
            row.Name = name;
        }

        if (args.ContainsKey("tab_title"))       row.TabTitle       = ToolArgs.Raw(args, "tab_title") ?? string.Empty;
        if (args.ContainsKey("initial_command")) row.InitialCommand = ToolArgs.Raw(args, "initial_command");
        if (args.ContainsKey("variables"))       row.OverridesText  = ToolArgs.Raw(args, "variables") ?? string.Empty;
        if (ToolArgs.Str(args, "new_name") is { } renamed) row.Name = renamed;

        if (!editor.IsValid) return ToolResult.Error("Every environment needs a name, and no two may share one.");
        editor.Apply();
        _shell.SaveFeatureConfig(_config);
        return ToolResult.Ok($"{(added ? "added" : "saved")} {row.Name}", $"{(added ? "Added" : "Saved")} the {row.Name} environment.");
    }

    private ToolResult RemoveEnvironment(string name)
    {
        var editor = new ConsoleEnvironmentsEditorViewModel(_config);
        if (editor.Environments.FirstOrDefault(each => string.Equals(each.Name, name, StringComparison.OrdinalIgnoreCase)) is not { } row)
            return ToolResult.Error($"No environment is named '{name}'.");
        editor.Selected = row;
        if (!editor.RemoveCommand.CanExecute(null)) return ToolResult.Error("The last environment cannot be removed: a console needs one to open with.");
        editor.RemoveCommand.Execute(null);
        editor.Apply();
        _shell.SaveFeatureConfig(_config);
        return ToolResult.Ok($"removed {name}", $"Removed the {name} environment.");
    }

    private ToolResult SetFolderEnvironment(string folder, string? environment)
    {
        var comparison = _files.GetNameComparison(folder);
        if (environment is null)
        {
            if (_config.FolderBindings.RemoveAll(binding => string.Equals(binding.FolderPath, folder, comparison)) == 0)
                return ToolResult.Error($"No environment is remembered for '{folder}'.");
            _shell.SaveFeatureConfig(_config);
            return ToolResult.Ok($"{folder} asks again", $"'{folder}' no longer remembers an environment.");
        }

        if (_config.FindEnvByName(environment) is not { } found) return ToolResult.Error($"No environment is named '{environment}'.");
        _config.BindFolder(folder, found.Name, comparison);
        _shell.SaveFeatureConfig(_config);
        return ToolResult.Ok($"{folder} opens in {found.Name}", $"'{folder}' now opens its consoles in {found.Name}.");
    }
}
