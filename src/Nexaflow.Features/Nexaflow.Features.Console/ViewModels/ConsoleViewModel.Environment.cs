using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Common;
using Nexaflow.Features.Console.Models;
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

    /// <summary>Whether the panel switches between the shell's live variables and a new shell's — a host that knows both.</summary>
    [ObservableProperty] private bool _switchesEnvironment;

    /// <summary>Which of the shell's environments the panel lists.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ListsLiveEnvironment), nameof(ListsStartupEnvironment))]
    private ShellEnvironmentView _shownEnvironment = ShellEnvironmentView.Live;

    partial void OnShownEnvironmentChanged(ShellEnvironmentView value) => RefreshEnvVars(atPrompt: false);

    /// <summary>The panel lists the variables the shell holds now; set to show them.</summary>
    public bool ListsLiveEnvironment
    {
        get => ShownEnvironment == ShellEnvironmentView.Live;
        set { if (value) ShownEnvironment = ShellEnvironmentView.Live; }
    }

    /// <summary>The panel lists the variables a new shell starts with; set to show them.</summary>
    public bool ListsStartupEnvironment
    {
        get => ShownEnvironment == ShellEnvironmentView.Startup;
        set { if (value) ShownEnvironment = ShellEnvironmentView.Startup; }
    }

    /// <summary>
    /// The shell is there and its host has said whose variables it has: a shell whose host knows its environment lists it — live, or as
    /// a new shell starts where it reads a startup file — and edits go to that shell; this computer's own shell lists this computer's.
    /// </summary>
    private void AdoptShellEnvironment(IShellEnvironment? environment)
    {
        if (_disposed) return;
        _variables.Adopt(environment);
        if (environment is { Views: [var first, ..] views })
        {
            SwitchesEnvironment = views.Count > 1;
            EnvScopes           = [EnvScope.Live];
            _ = OfferStartupScopeAsync();
            if (ShownEnvironment != first)
            {
                ShownEnvironment = first;   // lists it
                return;
            }
        }
        RefreshEnvVars(atPrompt: false);
    }

    private async Task OfferStartupScopeAsync()
    {
        if (await _variables.OffersStartupAsync(_closing.Token))
            await _shell.RunOnUiAsync(() => EnvScopes = [EnvScope.Live, EnvScope.Startup]);
    }

    /// <summary>Lists the shell's variables again. At a prompt only the live ones are read — a new shell's are read when shown, and after
    /// one is kept for them.</summary>
    private void RefreshEnvVars(bool atPrompt)
    {
        if (atPrompt && _variables.Host is not null && ShownEnvironment != ShellEnvironmentView.Live) return;
        _ = ListEnvVarsAsync(ShownEnvironment, ++_envListing);
    }

    private async Task ListEnvVarsAsync(ShellEnvironmentView view, int listing)
    {
        if (await _variables.ListAsync(view, _closing.Token) is not { } variables) return;   // not known: what is listed stands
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

    /// <summary>Scopes the editor offers: this computer's for its own shell, and for a shell whose host knows its environment the shell's
    /// own — live, and for new shells where it keeps a startup file.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EnvScopeChoices), nameof(EnvEditScopeChoice))]
    private IReadOnlyList<EnvScope> _envScopes = [EnvScope.Session, EnvScope.User, EnvScope.Machine];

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
        EnvScope.Live    => Str.Get("Console.EnvEdit.Scope.Live"),
        EnvScope.Startup => Str.Get("Console.EnvEdit.Scope.Startup"),
        _                => scope.ToString(),
    };

    /// <summary>The name is fixed when editing an existing variable; only a new one names itself.</summary>
    public bool EnvEditNameReadOnly => !EnvEditIsNew;

    /// <summary>The scope an edit starts at: the one matching what the panel lists.</summary>
    private EnvScope DefaultEnvScope
        => _variables.Host is null                                                                  ? EnvScope.Session
         : ShownEnvironment == ShellEnvironmentView.Startup && EnvScopes.Contains(EnvScope.Startup) ? EnvScope.Startup
         : EnvScope.Live;

    [RelayCommand]
    private void EditEnvVar(EnvVar? variable)
    {
        if (variable is null) return;
        EnvEditIsNew   = false;
        EnvEditName    = variable.Name;
        EnvEditValue   = variable.Value;
        EnvEditScope   = DefaultEnvScope;
        EnvEditVisible = true;
    }

    [RelayCommand]
    private void AddEnvVar()
    {
        EnvEditIsNew   = true;
        EnvEditName    = string.Empty;
        EnvEditValue   = string.Empty;
        EnvEditScope   = DefaultEnvScope;
        EnvEditVisible = true;
    }

    [RelayCommand]
    private async Task ConfirmEnvEdit()
    {
        EnvEditVisible = false;
        var name = EnvEditName.Trim();
        if (name.Length == 0 || !await WriteEnvVarAsync(EnvEditScope, name, EnvEditValue)) return;

        // The shell's own list follows the shell: a live change at the prompt after its export, a kept one as it is read again.
        if (_variables.Host is not null) return;

        // This computer's: a Session write shows at the next prompt's listing, a User or Machine one at once — shown now either way.
        var existing = EnvVars.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) existing.Value = EnvEditValue;
        else
        {
            EnvVars.Add(new EnvVar { Name = name, Value = EnvEditValue });
            FilterEnvVars();
        }
    }

    [RelayCommand]
    private void CancelEnvEdit() => EnvEditVisible = false;

    /// <summary>
    /// Writes a variable at <paramref name="scope"/>: the running shell for <see cref="EnvScope.Session"/> and <see cref="EnvScope.Live"/>
    /// (a <c>set</c> it runs, so it takes effect there); the Windows user's own environment; the machine's, through the elevated bridge;
    /// or a shell host's startup file, so new shells start with it. Whether it was written.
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
            case EnvScope.Session or EnvScope.Live:
                SendCommand(_session.Dialect.FormatSetCommand(name, value));
                return true;

            case EnvScope.Startup:
                var (kept, message) = await _variables.KeepForNewShellsAsync(name, value, _closing.Token);
                switch (kept)
                {
                    case StartupKeeping.NoStartupFile: _shell.ShowError(Str.Get("Console.EnvEdit.NoStartupFile")); return false;
                    case StartupKeeping.CannotKeep:    _shell.ShowError(Str.Format("Console.EnvEdit.CannotKeepFormat", name)); return false;
                    case StartupKeeping.Failed:
                        if (message is not null) _shell.ShowError(Str.Format("Console.EnvEdit.StartupFailedFormat", name, message));
                        return false;
                }
                if (ShownEnvironment == ShellEnvironmentView.Startup) RefreshEnvVars(atPrompt: false);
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
