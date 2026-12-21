using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.SystemInfo.ClientTools;
using Nexaflow.Features.SystemInfo.Models;
using Nexaflow.Features.SystemInfo.Services;
using Nexaflow.Interaction;
using Nexaflow.Localization;

namespace Nexaflow.Features.SystemInfo.ViewModels;

/// <summary>
/// The Environment Variables page. Shows User and Machine scopes; User edits happen in-process,
/// Machine edits go through the elevated bridge (UAC). Long values like PATH get a roomy multiline editor
/// and a per-entry list (<see cref="EnvValueEntries"/>). Surfaces a summary + read/act tools to the AI.
/// </summary>
public sealed partial class EnvironmentVariablesViewModel : ObservableObject, IPageViewModel, IDisposable
{
    private readonly IShellServices _shell;
    private readonly IEnvVarsCollector _collector;
    private readonly IUserEnvVarWriter _userWriter;
    private readonly CancellationTokenSource _cts = new();
    private EnvVarsBundle? _bundle;
    private string? _reselectName;

    /// <summary>What the box and a search narrow the scope's variables to, by name or value.</summary>
    private readonly NamedRowFilter<EnvVarRow> _filter = new(r => r.Name, r => [r.Name, r.Value]);

    /// <summary>Every variable of the scope on screen, which the filter narrows.</summary>
    private IReadOnlyList<EnvVarRow> _scopeRows = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedScopeOption))]
    private EnvScope _selectedScope = EnvScope.User;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditSelection))]
    [NotifyPropertyChangedFor(nameof(IsEditorReadOnly))]
    [NotifyPropertyChangedFor(nameof(SelectedScopeLabel))]
    [NotifyPropertyChangedFor(nameof(SelectedName))]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    private EnvVarRow? _selectedVariable;

    [ObservableProperty]
    private string _filterText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditingList))]
    private string _editValue = "";

    [ObservableProperty]
    private string _newEntry = "";

    /// <summary>The variables of the scope on screen that the filter keeps.</summary>
    public ObservableCollection<EnvVarRow> VisibleVariables { get; } = [];

    /// <summary>The value being edited, as the entries it lists (PATH editing).</summary>
    public ObservableCollection<string> EditEntries { get; } = [];

    /// <summary>The scopes the page offers.</summary>
    public IReadOnlyList<ScopeOption> Scopes => ScopeOption.Offered;

    /// <summary>The scope on screen, as the picker shows it.</summary>
    public ScopeOption SelectedScopeOption
    {
        get => Scopes.First(o => o.Scope == SelectedScope);
        set { if (value is not null) SelectedScope = value.Scope; }
    }

    /// <summary>The selected variable's name, or that none is selected.</summary>
    public string SelectedName => SelectedVariable?.Name ?? Str.Get("SystemInfo.EnvVars.NoneSelected");

    /// <summary>The selected variable's scope in the user's language; empty with none selected.</summary>
    public string SelectedScopeLabel => SelectedVariable is { } row ? ScopeOption.LabelOf(row.Scope) : "";

    /// <summary>A variable is selected (both User and Machine scopes are editable).</summary>
    public bool CanEditSelection => SelectedVariable is not null;

    /// <summary>The value editor is read-only only when nothing is selected.</summary>
    public bool IsEditorReadOnly => SelectedVariable is null;

    /// <summary>Show the per-entry editor when the value being edited lists entries.</summary>
    public bool IsEditingList => EnvValueEntries.IsList(EditValue);

    private string _contextText = "Environment variables: still gathering…";

    public EnvironmentVariablesViewModel(IShellServices shell) : this(shell, new EnvVarsCollector(), new UserEnvVarWriter()) { }

    public EnvironmentVariablesViewModel(IShellServices shell, IEnvVarsCollector collector, IUserEnvVarWriter userWriter)
    {
        _shell = shell;
        _collector = collector;
        _userWriter = userWriter;
        Refresh();
    }

    partial void OnFilterTextChanged(string value)
    {
        // Typing over the box drops whatever "?" put behind it — the text on screen is always what is
        // being filtered by.
        if (!_suppressFilterReset) ClearSearchState();
        _filter.Text = value;
        ShowVisible();
    }

    partial void OnSelectedScopeChanged(EnvScope value)
    {
        // The page shows one scope at a time, so a search of the old one describes rows that are no
        // longer on screen.
        ClearSearchCommand.Execute(null);
        PopulateScope();
    }

    partial void OnSelectedVariableChanged(EnvVarRow? value) => EditValue = value?.Value ?? "";

    partial void OnEditValueChanged(string value) => EditEntries.SyncTo(EnvValueEntries.Split(value));

    [RelayCommand]
    private void Refresh() => _ = ReadAgainAsync();

    /// <summary>Reads the variables again in the background and shows them; completes when they are shown (at once, if a read is already under way).</summary>
    internal Task ReadAgainAsync()
    {
        if (IsLoading) return Task.CompletedTask;
        IsLoading = true;

        var done = new TaskCompletionSource();
        var task = new LoadEnvVarsTask(_collector);
        _shell.QueueBackgroundTask(task, onComplete: ok =>
        {
            if (ok && task.Result is { } bundle) Load(bundle);
            else if (_bundle is null) _contextText = "Environment variables: they could not be read.";
            IsLoading = false;
            done.TrySetResult();
        }, _cts.Token);
        return done.Task;
    }

    /// <summary>Shows the variables a gather read in place of the last ones.</summary>
    internal void Load(EnvVarsBundle bundle)
    {
        _bundle = bundle;
        PopulateScope();
        _contextText = bundle.Describe(Environment.MachineName);
    }

    private void PopulateScope()
    {
        if (_bundle is null) return;
        _scopeRows = _bundle.ScopeRows(SelectedScope);
        ShowVisible();

        SelectedVariable = _reselectName is { } name
            ? _scopeRows.FirstOrDefault(v => v.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            : _scopeRows.FirstOrDefault();
        _reselectName = null;
    }

    /// <summary>Brings the shown names to what the filter keeps, changing only what differs.</summary>
    private void ShowVisible() => VisibleVariables.SyncTo([.. _scopeRows.Where(_filter.Keeps)]);

    // ── PATH-entry editing (each edit rewrites EditValue, which the entries are read back from) ──
    [RelayCommand] private void AddEntry()
    {
        if (string.IsNullOrWhiteSpace(NewEntry)) return;
        EditValue = EnvValueEntries.Append(EditValue, NewEntry.Trim());
        NewEntry = "";
    }

    [RelayCommand] private void RemoveEntry(string entry) => EditValue = EnvValueEntries.Remove(EditValue, entry);

    [RelayCommand] private void MoveEntryUp(string entry) => EditValue = EnvValueEntries.MoveUp(EditValue, entry);

    [RelayCommand] private void MoveEntryDown(string entry) => EditValue = EnvValueEntries.MoveDown(EditValue, entry);

    // ── Save / Delete / Add ─────────────────────────────────────────────────────────────────────
    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private async Task Save()
    {
        if (SelectedVariable is not { } row) return;
        await SetVariableAsync(row.Scope, row.Name, EditValue);
    }

    [RelayCommand(CanExecute = nameof(CanEditSelection))]
    private async Task Delete()
    {
        if (SelectedVariable is not { } row) return;
        var confirmed = await _shell.ConfirmAsync(Str.Get("SystemInfo.EnvVars.DeleteTitle"),
            row.Scope == EnvScope.User ? Str.Format("SystemInfo.EnvVars.DeleteUserFormat", row.Name)
                                       : Str.Format("SystemInfo.EnvVars.DeleteMachineFormat", row.Name));
        if (confirmed) await DeleteVariableAsync(row.Scope, row.Name);
    }

    [RelayCommand]
    private void AddNew()
    {
        _shell.ShowPrompt(Str.Get("SystemInfo.EnvVars.NewTitle"), Str.Get("SystemInfo.EnvVars.NewLabel"), "",
            onConfirm: name =>
            {
                if (!string.IsNullOrWhiteSpace(name))
                    _ = SetVariableAsync(SelectedScope, name.Trim(), "");
            },
            onCancel: () => { });
    }

    /// <summary>Sets a variable: User in-process (no UAC), Machine via the bridge (UAC). Shared by UI + tools.</summary>
    internal async Task<bool> SetVariableAsync(EnvScope scope, string name, string value)
    {
        bool ok;
        if (scope == EnvScope.Machine)
        {
            var res = await _shell.RunElevatedAsync(ElevatedRequest.Single(ElevatedOps.EnvSet,
                (ElevatedArgs.EnvName, name), (ElevatedArgs.EnvValue, value), (ElevatedArgs.EnvTarget, "Machine")));
            if (!res.Success && !res.WasDeclined) _shell.ShowError(res.Message);
            ok = res.Success;
        }
        else
        {
            ok = TrySetUser(name, value);
        }

        if (ok) { _reselectName = name; Refresh(); }
        return ok;
    }

    /// <summary>Deletes a variable: User in-process, Machine via the bridge. Shared by UI + tools.</summary>
    internal async Task<bool> DeleteVariableAsync(EnvScope scope, string name)
    {
        bool ok;
        if (scope == EnvScope.Machine)
        {
            var res = await _shell.RunElevatedAsync(ElevatedRequest.Single(ElevatedOps.EnvDelete,
                (ElevatedArgs.EnvName, name), (ElevatedArgs.EnvTarget, "Machine")));
            if (!res.Success && !res.WasDeclined) _shell.ShowError(res.Message);
            ok = res.Success;
        }
        else
        {
            ok = TrySetUser(name, null);
        }

        if (ok) Refresh();
        return ok;
    }

    private bool TrySetUser(string name, string? value)
    {
        try { _userWriter.Set(name, value); return true; }
        catch (Exception ex) { _shell.ShowError(Str.Format("SystemInfo.EnvVars.UpdateFailedFormat", name, ex.Message)); return false; }
    }

    internal IReadOnlyList<EnvVarRow> ScopeRows(EnvScope scope) => _bundle?.ScopeRows(scope) ?? [];

    // ── IPageViewModel ──────────────────────────────────────────────────────────────────────────
    public string GetContext() =>
        IsLoading && _bundle is null ? "Environment variables: still gathering…" : _contextText;

    public bool IsContextReady => !IsLoading;

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new EnvVarTools.GetEnvironmentVariables(this),
        new DelegateClientTool(
            "refresh_environment_variables",
            "Read the environment variables again now, as the page's refresh button does, and answer how they stand.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                await ReadAgainAsync();
                return ToolResult.Ok("read again", GetContext());
            }),
        new EnvVarTools.GetEnvironmentVariable(this),
        new EnvVarTools.SetEnvironmentVariable(this),
        new EnvVarTools.DeleteEnvironmentVariable(this),
    ];

    public string? GetSecurityContext() => "system-env-vars";

    public ContextSecurityRisk GetContextSecurityRisk() => ContextSecurityRisk.High;

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
