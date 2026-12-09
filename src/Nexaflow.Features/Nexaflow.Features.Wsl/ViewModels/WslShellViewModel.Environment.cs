using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Interaction;
using Nexaflow.IO.Common.Terminal;
using Nexaflow.IO.Terminal;
using Nexaflow.Localization;

namespace Nexaflow.Features.Wsl.ViewModels;

/// <summary>A scope a variable can be written at, with the words the edit card shows for it.</summary>
public sealed record WslVariableScope(EnvScope Scope, string Label);

// ── The Environment panel and the variable editor ─────────────────────────────
//
// The variables are the distro's, never Windows': what the shell holds now (Live, written by the shell integration at each prompt) or
// what a new login shell starts with (Startup). An edit is an export in the running shell, or a line kept in the startup file the login
// shell reads, between Nexaflow's own marks.
public sealed partial class WslShellViewModel
{
    private readonly ShellVariables _variables;

    // Each listing of the variables, so one overtaken by a later one is not shown.
    private int _envListing;

    /// <summary>The distro's variables, by name.</summary>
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

    /// <summary>Whether the panel switches between the shell's live variables and a new shell's — a shell whose prompts report them.</summary>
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
    /// The shell is there and the distro has said what its environment is: the panel lists what the distro first offers — live where the
    /// shell's prompts report it, a new shell's otherwise — and a variable can be kept for new shells once the distro names a startup file.
    /// </summary>
    private void AdoptShellEnvironment(IShellEnvironment? environment)
    {
        if (_disposed) return;
        _variables.Adopt(environment);
        if (_session.Route.Files.GetProgramHost(CurrentPath) is { } host) _ = _drives.LearnAsync(host, CurrentPath, _closing.Token);
        if (environment is { Views: [var first, ..] views })
        {
            SwitchesEnvironment = views.Count > 1;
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
        if (atPrompt && ShownEnvironment != ShellEnvironmentView.Live) return;
        _ = ListEnvVarsAsync(ShownEnvironment, ++_envListing);
    }

    private async Task ListEnvVarsAsync(ShellEnvironmentView view, int listing)
    {
        if (await _variables.ListAsync(view, _closing.Token) is not { } variables) return;   // not known: what is listed stands
        await _shell.RunOnUiAsync(() =>
        {
            if (listing != _envListing || _disposed) return;
            EnvVars.Clear();
            foreach (var variable in variables) EnvVars.Add(variable);
            FilterEnvVars();
        });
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
    private EnvScope _envEditScope = EnvScope.Live;

    /// <summary>Scopes the editor offers: the running shell, and new shells once the distro names a startup file to keep a line in.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EnvScopeChoices), nameof(EnvEditScopeChoice))]
    private IReadOnlyList<EnvScope> _envScopes = [EnvScope.Live];

    /// <summary>The scopes, each with its words.</summary>
    public IReadOnlyList<WslVariableScope> EnvScopeChoices => [.. EnvScopes.Select(scope => new WslVariableScope(scope, ScopeLabel(scope)))];

    /// <summary>The scope chosen in the editor, as the selector shows it.</summary>
    public WslVariableScope? EnvEditScopeChoice
    {
        get => EnvScopeChoices.FirstOrDefault(choice => choice.Scope == EnvEditScope);
        set { if (value is not null) EnvEditScope = value.Scope; }
    }

    private static string ScopeLabel(EnvScope scope)
        => scope == EnvScope.Startup ? Str.Get("Wsl.EnvEdit.Scope.Startup") : Str.Get("Wsl.EnvEdit.Scope.Live");

    /// <summary>The name is fixed when editing an existing variable; only a new one names itself.</summary>
    public bool EnvEditNameReadOnly => !EnvEditIsNew;

    /// <summary>The scope an edit starts at: the one matching what the panel lists.</summary>
    private EnvScope DefaultEnvScope
        => ShownEnvironment == ShellEnvironmentView.Startup && EnvScopes.Contains(EnvScope.Startup) ? EnvScope.Startup : EnvScope.Live;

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

    /// <summary>Saves the edit. The list follows the shell: a live change at the prompt after its export, a kept one as it is read again.</summary>
    [RelayCommand]
    private async Task ConfirmEnvEdit()
    {
        EnvEditVisible = false;
        var name = EnvEditName.Trim();
        if (name.Length > 0) await WriteEnvVarAsync(EnvEditScope, name, EnvEditValue);
    }

    [RelayCommand]
    private void CancelEnvEdit() => EnvEditVisible = false;

    /// <summary>
    /// Writes a variable at <paramref name="scope"/>: an <c>export</c> the running shell runs for <see cref="EnvScope.Live"/>, or a line in
    /// the startup file the distro's login shell reads for <see cref="EnvScope.Startup"/>, so new shells start with it. A name the shell
    /// cannot take is refused. Whether it was written.
    /// </summary>
    public async Task<bool> WriteEnvVarAsync(EnvScope scope, string name, string value)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (!_session.Dialect.NamesVariable(name))
        {
            _shell.ShowError(Str.Format("Wsl.EnvEdit.NotANameFormat", name));
            return false;
        }

        switch (scope)
        {
            case EnvScope.Live:
                SendCommand(_session.Dialect.FormatSetCommand(name, value));
                return true;

            case EnvScope.Startup:
                var (kept, message) = await _variables.KeepForNewShellsAsync(name, value, _closing.Token);
                switch (kept)
                {
                    case StartupKeeping.NoStartupFile: _shell.ShowError(Str.Get("Wsl.EnvEdit.NoStartupFile")); return false;
                    case StartupKeeping.CannotKeep:    _shell.ShowError(Str.Format("Wsl.EnvEdit.CannotKeepFormat", name)); return false;
                    case StartupKeeping.Failed:
                        if (message is not null) _shell.ShowError(Str.Format("Wsl.EnvEdit.StartupFailedFormat", name, message));
                        return false;
                }
                if (ShownEnvironment == ShellEnvironmentView.Startup) RefreshEnvVars(atPrompt: false);
                return true;

            default:
                return false;   // Windows' own scopes are the Console's
        }
    }
}
