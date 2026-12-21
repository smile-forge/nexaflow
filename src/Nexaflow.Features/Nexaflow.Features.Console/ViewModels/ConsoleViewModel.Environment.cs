using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Common;
using Nexaflow.Interaction;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.IO.Terminal;
using Nexaflow.Localization;

namespace Nexaflow.Features.Console.ViewModels;

/// <summary>A scope a variable can be written at, with the words the edit overlay shows for it.</summary>
public sealed record EnvScopeChoice(EnvScope Scope, string Label);

// ── The Environment panel, the variable editor and the launch picker ─────────
public sealed partial class ConsoleViewModel
{
    private readonly ShellVariables _variables;

    // Each listing of the variables, so one overtaken by a later one is not shown.
    private int _envListing;

    /// <summary>The shell's variables, by name: its host's where it can say, this computer's for this computer's shell.</summary>
    public ObservableCollection<EnvVar> EnvVars { get; } = [];

    /// <summary>The variables the filter lets through — what the Environment panel lists.</summary>
    public ObservableCollection<EnvVar> VisibleEnvVars { get; } = [];

    /// <summary>Filter text for the Environment panel: matches a name or a value, ignoring case.</summary>
    [ObservableProperty] private string _envFilter = string.Empty;

    partial void OnEnvFilterChanged(string value) => FilterEnvVars();

    private void FilterEnvVars()
    {
        var shown = EnvVars.Where(MatchesEnvFilter).ToList();
        if (shown.SequenceEqual(VisibleEnvVars)) return;
        VisibleEnvVars.Clear();
        foreach (var variable in shown) VisibleEnvVars.Add(variable);
    }

    private bool MatchesEnvFilter(EnvVar variable)
        => string.IsNullOrWhiteSpace(EnvFilter)
           || variable.Name.Contains(EnvFilter, StringComparison.OrdinalIgnoreCase)
           || variable.Value.Contains(EnvFilter, StringComparison.OrdinalIgnoreCase);

    /// <summary>The shell is there and has said whose variables it has — this computer's, for the command prompt — so they are listed.</summary>
    private void AdoptShellEnvironment(IShellEnvironment? environment)
    {
        if (_disposed) return;
        _variables.Adopt(environment);
        RefreshEnvVars();
    }

    /// <summary>Lists the shell's variables again — when the shell is there, and at each prompt, where a <c>set</c> may have changed them.</summary>
    private void RefreshEnvVars() => _ = ListEnvVarsAsync(++_envListing);

    private async Task ListEnvVarsAsync(int listing)
    {
        if (await _variables.ListAsync(ShellEnvironmentView.Live, _closing.Token) is not { } variables) return;   // not known: what is listed stands
        await _shell.RunOnUiAsync(() =>
        {
            if (listing != _envListing || _disposed) return;
            ShowEnvVars(variables);
        });
    }

    private void ShowEnvVars(IEnumerable<EnvVar> variables)
    {
        EnvVars.Clear();
        foreach (var variable in variables) EnvVars.Add(variable);
        FilterEnvVars();
    }

    [RelayCommand]
    private async Task CopyEnvVar(EnvVar? variable)
    {
        if (variable is null) return;
        await _shell.Clipboard.WriteAsync(ComposedPayload.OfText($"{variable.Name}={variable.Value}"));
    }

    // ── The variable editor ───────────────────────────────────────────────

    [ObservableProperty] private bool _envEditVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EnvEditNameReadOnly))]
    private bool _envEditIsNew;

    [ObservableProperty] private string _envEditName = string.Empty;
    [ObservableProperty] private string _envEditValue = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EnvEditScopeChoice))]
    private EnvScope _envEditScope = EnvScope.Session;

    /// <summary>Scopes the editor offers: the running shell, the Windows user's own environment, and the machine's.</summary>
    public IReadOnlyList<EnvScope> EnvScopes { get; } = [EnvScope.Session, EnvScope.User, EnvScope.Machine];

    /// <summary>The scopes, each with its words.</summary>
    public IReadOnlyList<EnvScopeChoice> EnvScopeChoices => [.. EnvScopes.Select(scope => new EnvScopeChoice(scope, ScopeLabel(scope)))];

    /// <summary>The scope chosen in the editor, as the selector shows it.</summary>
    public EnvScopeChoice? EnvEditScopeChoice
    {
        get => EnvScopeChoices.FirstOrDefault(choice => choice.Scope == EnvEditScope);
        set { if (value is not null) EnvEditScope = value.Scope; }
    }

    private static string ScopeLabel(EnvScope scope) => scope switch
    {
        EnvScope.Session => Str.Get("Console.EnvEdit.Scope.Session"),
        EnvScope.User    => Str.Get("Console.EnvEdit.Scope.User"),
        EnvScope.Machine => Str.Get("Console.EnvEdit.Scope.Machine"),
        _                => scope.ToString(),
    };

    /// <summary>The name is fixed when editing an existing variable; only a new one names itself.</summary>
    public bool EnvEditNameReadOnly => !EnvEditIsNew;

    [RelayCommand]
    private void EditEnvVar(EnvVar? variable)
    {
        if (variable is null) return;
        EnvEditIsNew   = false;
        EnvEditName    = variable.Name;
        EnvEditValue   = variable.Value;
        EnvEditScope   = EnvScope.Session;
        EnvEditVisible = true;
    }

    [RelayCommand]
    private void AddEnvVar()
    {
        EnvEditIsNew   = true;
        EnvEditName    = string.Empty;
        EnvEditValue   = string.Empty;
        EnvEditScope   = EnvScope.Session;
        EnvEditVisible = true;
    }

    [RelayCommand]
    private async Task ConfirmEnvEdit()
    {
        EnvEditVisible = false;
        var name = EnvEditName.Trim();
        if (name.Length > 0) await SaveEnvVarAsync(EnvEditScope, name, EnvEditValue);
    }

    /// <summary>Writes a variable at <paramref name="scope"/> and lists it as it now stands. Whether it was written.</summary>
    private async Task<bool> SaveEnvVarAsync(EnvScope scope, string name, string value)
        {
            if (!await WriteEnvVarAsync(scope, name, value)) return false;

            // This computer's: a Session write shows at the next prompt's listing, a User or Machine one at once — shown now either way.
            var existing = EnvVars.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) existing.Value = value;
            else
            {
                EnvVars.Add(new EnvVar { Name = name, Value = value });
                FilterEnvVars();
            }
            return true;
        }

    [RelayCommand]
    private void CancelEnvEdit() => EnvEditVisible = false;

    /// <summary>
    /// Writes a variable at <paramref name="scope"/>: the running shell for <see cref="EnvScope.Session"/> (a <c>set</c> it runs, so it
    /// takes effect there); the Windows user's own environment; or the machine's, through the elevated bridge. Whether it was written.
    /// </summary>
    public async Task<bool> WriteEnvVarAsync(EnvScope scope, string name, string value)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (!_session.Dialect.NamesVariable(name))
        {
            _shell.ShowError(Str.Format("Console.EnvEdit.NotANameFormat", name));
            return false;
        }

        switch (scope)
        {
            case EnvScope.Session:
                SendCommand(_session.Dialect.FormatSetCommand(name, value));
                return true;

            case EnvScope.User:
                try
                {
                    Environment.SetEnvironmentVariable(name, value, EnvironmentVariableTarget.User);
                    return true;
                }
                catch (Exception ex)
                {
                    _shell.ShowError(Str.Format("Console.EnvEdit.UserSetFailed", name, ex.Message));
                    return false;
                }

            case EnvScope.Machine:
                var result = await _shell.RunElevatedAsync(ElevatedRequest.Single(
                    ElevatedOps.EnvSet,
                    (ElevatedArgs.EnvName,   name),
                    (ElevatedArgs.EnvValue,  value),
                    (ElevatedArgs.EnvTarget, "Machine")));
                if (!result.Success && !result.WasDeclined) _shell.ShowError(result.Message);
                return result.Success;

            default:
                return false;
        }
    }

    // ── The launch picker ─────────────────────────────────────────────────

    [ObservableProperty] private bool _envPickerVisible;
    [ObservableProperty] private bool _alwaysUseHere;

    /// <summary>The environments the launch picker offers.</summary>
    public ObservableCollection<TerminalEnvironment> EnvPickerOptions { get; } = [];

    private string? _pickerFolder;

    /// <summary>Asks which environment to use for <paramref name="folder"/> — a console opened with Cmd Here on a folder no environment
    /// is pinned to, when there is a choice.</summary>
    public void ShowEnvironmentPicker(IEnumerable<TerminalEnvironment> options, string folder)
    {
        EnvPickerOptions.Clear();
        foreach (var option in options) EnvPickerOptions.Add(option);
        _pickerFolder    = folder;
        AlwaysUseHere    = false;
        EnvPickerVisible = true;
    }

    [RelayCommand]
    private void PickEnvironment(TerminalEnvironment? env)
    {
        EnvPickerVisible = false;
        if (env is null) return;

        ApplyPickedEnvironment(env);
        if (AlwaysUseHere && _pickerFolder is { } folder)
        {
            _config.BindFolder(folder, env.Name, _files.GetNameComparison(folder));
            _shell.SaveFeatureConfig(_config);
        }
    }

    [RelayCommand]
    private void CancelEnvPicker()
    {
        EnvPickerVisible = false;
        // No choice made: the first environment it is.
        if (_config.Environments.FirstOrDefault() is { } first) ApplyPickedEnvironment(first);
    }

    /// <summary>The picked environment, applied to the shell already running: its variables by <c>set</c>, then its start-up command.</summary>
    private void ApplyPickedEnvironment(TerminalEnvironment env)
    {
        _activeEnv = env;
        SyncTabMeta();

        foreach (var (name, value) in env.EnvOverrides)
            SendCommand(_session.Dialect.FormatSetCommand(name, value));

        if (!string.IsNullOrEmpty(env.InitialCommand))
        {
            if (!IsBusy) SendCommand(env.InitialCommand);
            else         _pendingInitCmd = env.InitialCommand;
        }
    }
}
