using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.WindowsRegistry.ClientTools;
using Nexaflow.Features.WindowsRegistry.Model;
using Nexaflow.Features.WindowsRegistry.Services;
using Nexaflow.Interaction;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsRegistry.ViewModels;

/// <summary>
/// Drives the registry viewer: the hive tree, the value list, navigation (breadcrumb/title via
/// <see cref="NavigationChanged"/>), the in-tab prompt and the questions a change asks first. What a key holds is read
/// through <see cref="RegistryKeyReader"/>; every change is made by <see cref="RegistryEditor"/> or, to and from a
/// <c>.reg</c> file, <see cref="RegistryTransfer"/>.
/// </summary>
public sealed partial class RegistryViewModel : ObservableObject, IPageViewModel, IDisposable
{
    private readonly IShellServices _shell;
    private readonly RegistryEditor _editor;
    private readonly RegistryTransfer _transfer;
    private readonly CancellationTokenSource _cts = new();

    /// <summary>The workspace shell, for the registry client tools to marshal UI work via RunOnUiAsync.</summary>
    internal IShellServices Shell => _shell;

    // Guards programmatic UI sync (tree selection / hive dropdown) from re-triggering navigation.
    private bool _suppressSync;

    // The tree's root ("base"): the hive when browsing, or a specific key when the tab was pinned/opened rooted at
    // that key. Navigation stays at or below the base.
    private RegistryKeyPath _base = RegistryKeyPath.HiveOf(RegistryRoot.CurrentUser);

    public ObservableCollection<RegistryTreeNode> TreeRoots { get; } = [];
    public ObservableCollection<RegistryValue>    Values    { get; } = [];

    /// <summary>The key the page is on: the one selected in the tree, whose values the list shows.</summary>
    public RegistryKeyPath Current { get; private set; } = RegistryKeyPath.HiveOf(RegistryRoot.CurrentUser);

    public RegistryRoot CurrentRoot    => Current.Root;
    public string       CurrentSubPath => Current.SubPath;

    [ObservableProperty] private string         _currentKeyPath = RegistryRoot.CurrentUser.Token;
    [ObservableProperty] private RegistryValue? _selectedValue;
    [ObservableProperty] private RegistryRoot   _selectedHive = RegistryRoot.CurrentUser;

    /// <summary>The tree's selected node. The tree and the page agree on it both ways: picking a node goes to its key, and
    /// going to a key — a crumb, a search hit, a tool — selects its node.</summary>
    [ObservableProperty] private RegistryTreeNode? _selectedNode;

    /// <summary>Hive options for the dropdown.</summary>
    public IReadOnlyList<RegistryRoot> Hives => RegistryRoot.All;

    /// <summary>Raised on navigation so the page can update its breadcrumb and "Reg: …" title.</summary>
    public event Action<IReadOnlyList<(string Label, string Path)>>? NavigationChanged;

    public RegistryViewModel(IShellServices shell)
    {
        _shell    = shell;
        _editor   = new RegistryEditor(shell);
        _transfer = new RegistryTransfer(shell);
        NavigateTo(RegistryRoot.CurrentUser.Token);
    }

    /// <summary>Navigates to an absolute path (<c>HKCU\Software\Foo</c>) and syncs the tree + dropdown.</summary>
    public void NavigateTo(string fullPath)
    {
        if (RegistryKeyPath.TryParse(fullPath, out var key)) GoTo(key);
    }

    /// <summary>Roots the tree at <paramref name="fullPath"/> so that key is the tree's top node and
    /// navigation can't go above it. Used when a tab is opened/pinned rooted at a key.</summary>
    public void RootAt(string fullPath)
    {
        if (!RegistryKeyPath.TryParse(fullPath, out var key)) return;
        BuildTreeBase(key);
        GoTo(key);
    }

    /// <summary>Re-roots the tree at the current key (used when pinning the tab to the ribbon).</summary>
    public void ResetRootToCurrentKey()
    {
        if (Current.IsHive) return;   // hive root — nothing to root
        RootAt(CurrentKeyPath);
    }

    /// <summary>Tree-selection handler — loads the node without re-driving the tree.</summary>
    public void OnTreeNodeSelected(RegistryTreeNode node)
    {
        if (_suppressSync) return;
        SetCurrent(node.Key);
    }

    partial void OnSelectedNodeChanged(RegistryTreeNode? oldValue, RegistryTreeNode? newValue)
    {
        oldValue?.IsSelected = false;
        if (newValue is null) return;
        newValue.IsSelected = true;
        OnTreeNodeSelected(newValue);
    }

    partial void OnSelectedHiveChanged(RegistryRoot value)
    {
        if (_suppressSync) return;
        NavigateTo(value.Token);
    }

    // ── Core navigation ────────────────────────────────────────────────────────
    private void GoTo(RegistryKeyPath key)
    {
        SetCurrent(key);
        ExpandToCurrent();
    }

    private void SetCurrent(RegistryKeyPath key)
    {
        // Rebuild the tree base only when navigation leaves it — another hive, or above the key the tab is rooted at
        // (rooting is set explicitly via RootAt and kept across navigation below it).
        if (TreeRoots.Count == 0 || !key.IsAtOrBelow(_base))
            BuildTreeBase(RegistryKeyPath.HiveOf(key.Root));

        Current        = key;
        CurrentKeyPath = key.FullPath;

        _suppressSync = true;
        SelectedHive  = key.Root;
        _suppressSync = false;

        LoadValues();
        NavigationChanged?.Invoke([.. key.KeysFrom(_base).Select(k => (k.Label, k.FullPath))]);
    }

    /// <summary>Rebuilds the single-node tree base at <paramref name="key"/>.</summary>
    private void BuildTreeBase(RegistryKeyPath key)
    {
        _base = key;
        TreeRoots.Clear();
        TreeRoots.Add(new RegistryTreeNode(key, key.FullPath));
    }

    private void LoadValues()
    {
        Values.Clear();
        foreach (var v in ReadValues(CurrentSubPath))
            Values.Add(v);
        SelectedValue = null;
    }

    private void ExpandToCurrent()
    {
        _suppressSync = true;
        try
        {
            var node = TreeRoots.FirstOrDefault();
            if (node is null) return;

            // Walk from the tree base down to the current key, expanding each ancestor. The base itself is not
            // force-expanded for a base-only target (a giant hive root would enumerate tens of thousands of keys).
            var names = Current.NamesBelow(_base);
            if (names.Count > 0)
            {
                node.IsExpanded = true;
                foreach (var name in names)
                {
                    if (node.ChildNamed(name) is not { } child) break;
                    node = child;
                    node.IsExpanded = true;
                }
            }
            SelectedNode = node;
        }
        finally { _suppressSync = false; }
    }

    // ── Reading (also used by the AI tools) ──────────────────────────────────────
    public IReadOnlyList<string> ReadSubKeys(string subPath) =>
        RegistryKeyReader.SubKeyNames(new RegistryKeyPath(CurrentRoot, subPath));

    /// <summary>The rows the value list shows for a key: the default value first — a stand-in when the key holds none —
    /// then the rest by name. A key that can't be read shows nothing.</summary>
    public IReadOnlyList<RegistryValue> ReadValues(string subPath)
    {
        if (RegistryKeyReader.Values(new RegistryKeyPath(CurrentRoot, subPath)) is not { } entries) return [];

        var rows = entries.Select(e => new RegistryValue(e.Name, e.Kind, e.Data)).ToList();
        if (!entries.Any(e => e.Name.Length == 0))
            rows.Add(RegistryValue.UnsetDefault());

        return [.. rows.OrderByDescending(v => v.IsDefault).ThenBy(v => v.RawName, StringComparer.OrdinalIgnoreCase)];
    }

    public RegistryValueKind? GetValueKind(string name) => RegistryKeyReader.ValueKind(Current, name);

    public void Refresh()
    {
        LoadValues();
        ReloadTreeAt(Current);
    }

    // ── Writing ──────────────────────────────────────────────────────────────────

    /// <summary>Creates or changes a value under the current key (used by UI edit and the AI tools).</summary>
    public async Task<bool> WriteValueAsync(string name, RegistryValueKind kind, string wire) =>
        Report(await _editor.SetValueAsync(Current, name, kind, wire, _cts.Token));

    /// <summary>Says why a change failed — a declined elevation needs no word — and whether it was made.</summary>
    private bool Report(RegistryWriteResult result)
    {
        if (result.Error is { } error) _shell.ShowError(error);
        return result.Succeeded;
    }

    // ── Value commands ───────────────────────────────────────────────────────────

    [RelayCommand]
    private void EditValue(RegistryValue? value)
    {
        value ??= SelectedValue;
        if (value is null) return;

        var seed = RegistryKeyReader.EditText(Current, value.RawName, value.Kind);
        ShowInputPrompt(Str.Format("WindowsRegistry.Prompt.EditValueTitleFormat", value.TypeLabel),
            Str.Format("WindowsRegistry.Prompt.ValueDataFormat", value.DisplayName), seed,
            async text =>
            {
                string wire;
                try { wire = RegistryValueCodec.ParseUserInput(text, value.Kind); }
                catch (Exception ex) { _shell.ShowError(Str.Format("WindowsRegistry.Error.InvalidDataFormat", value.TypeLabel, ex.Message)); return; }
                if (await WriteValueAsync(value.RawName, value.Kind, wire)) Refresh();
            },
            () => { },
            multiline: value.Kind == RegistryValueKind.MultiString);
    }

    [RelayCommand]
    private void NewValue(string kindName)
    {
        if (!Enum.TryParse<RegistryValueKind>(kindName, out var kind)) return;

        ShowInputPrompt(Str.Format("WindowsRegistry.Prompt.NewValueTitleFormat", RegistryValueCodec.TypeLabel(kind)),
            Str.Get("WindowsRegistry.Prompt.ValueName"), "",
            async name =>
            {
                name = name.Trim();
                if (name.Length == 0) { _shell.ShowError(Str.Get("WindowsRegistry.Error.EmptyValueName")); return; }
                var wire = RegistryValueCodec.ParseUserInput("", kind);
                if (await WriteValueAsync(name, kind, wire)) Refresh();
            },
            () => { });
    }

    [RelayCommand]
    private async Task DeleteValue(RegistryValue? value)
    {
        value ??= SelectedValue;
        if (value is null || value.IsDefault) return;   // the default value can't be deleted, only cleared
        var key = Current;

        if (!await _shell.ConfirmAsync(Str.Get("WindowsRegistry.Confirm.DeleteValueTitle"),
                Str.Format("WindowsRegistry.Confirm.DeleteValueFormat", value.DisplayName),
                Str.Get("WindowsRegistry.Confirm.Delete"), Str.Get("WindowsRegistry.Confirm.Cancel"), _cts.Token))
            return;

        if (Report(await _editor.DeleteValueAsync(key, value.RawName, _cts.Token)))
            Refresh();
    }

    // ── Key commands ─────────────────────────────────────────────────────────────

    [RelayCommand]
    private void NewKey()
    {
        ShowInputPrompt(Str.Get("WindowsRegistry.Prompt.NewKeyTitle"), Str.Get("WindowsRegistry.Prompt.KeyName"),
            Str.Get("WindowsRegistry.Prompt.NewKeyDefaultName"),
            async name =>
            {
                name = name.Trim();
                if (!RegistryKeyPath.IsValidName(name)) { _shell.ShowError(Str.Get("WindowsRegistry.Error.InvalidKeyName")); return; }
                var parent = Current;
                var child  = parent.Child(name);
                if (Report(await _editor.CreateKeyAsync(child, _cts.Token)))
                {
                    ReloadTreeAt(parent);
                    GoTo(child);
                }
            },
            () => { });
    }

    [RelayCommand]
    private void RenameKey()
    {
        if (Current.IsHive) return;   // can't rename a hive root
        // Captured before asking: what is renamed is exactly the key the question named.
        var key = Current;

        ShowInputPrompt(Str.Get("WindowsRegistry.Prompt.RenameKeyTitle"), Str.Get("WindowsRegistry.Prompt.NewName"), key.Leaf,
            async name =>
            {
                name = name.Trim();
                if (!RegistryKeyPath.IsValidName(name)) { _shell.ShowError(Str.Get("WindowsRegistry.Error.InvalidKeyName")); return; }
                if (string.Equals(name, key.Leaf, StringComparison.Ordinal)) return;
                if (Report(await _editor.RenameKeyAsync(key, name, _cts.Token)))
                {
                    ReloadTreeAt(key.Parent);
                    GoTo(key.Sibling(name));
                }
            },
            () => { });
    }

    [RelayCommand]
    private async Task DeleteKey()
    {
        if (Current.IsHive) return;   // can't delete a hive root
        // Captured before asking: what is deleted is exactly what the question named.
        var key = Current;

        if (!await _shell.ConfirmAsync(Str.Get("WindowsRegistry.Confirm.DeleteKeyTitle"),
                Str.Format("WindowsRegistry.Confirm.DeleteKeyFormat", key.FullPath),
                Str.Get("WindowsRegistry.Confirm.Delete"), Str.Get("WindowsRegistry.Confirm.Cancel"), _cts.Token))
            return;

        if (Report(await _editor.DeleteKeyAsync(key, _cts.Token)))
        {
            ReloadTreeAt(key.Parent);
            GoTo(key.Parent);
        }
    }

    // ── Export / Import ──────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task Export()
    {
        var key  = Current;
        var file = await _shell.PickSaveFileAsync(key.Label + ".reg", [".reg"], reach: FileReach.ThisComputer);
        if (file is null) return;

        var exitCode = await _transfer.ExportAsync(key, file, _cts.Token);
        if (exitCode != 0) _shell.ShowError(Str.Format("WindowsRegistry.Error.ExportFailedFormat", exitCode));
        else _shell.ShowNotification(Str.Format("WindowsRegistry.Notification.ExportedFormat", file));
    }

    [RelayCommand]
    private async Task Import()
    {
        var file = await _shell.PickOpenFileAsync([".reg"], reach: FileReach.ThisComputer);
        if (file is null) return;

        if (Report(await _transfer.ImportAsync(file, _cts.Token)))
        {
            Refresh();
            _shell.ShowNotification(Str.Get("WindowsRegistry.Notification.ImportComplete"));
        }
    }

    // ── Tree maintenance ─────────────────────────────────────────────────────────

    /// <summary>Re-reads <paramref name="key"/>'s subkeys in the tree, after a change under it.</summary>
    private void ReloadTreeAt(RegistryKeyPath key)
    {
        if (key.Root != _base.Root) return;
        var node = TreeRoots.FirstOrDefault();
        if (node is null) return;

        foreach (var name in key.NamesBelow(_base))
        {
            node.IsExpanded = true;
            if (node.ChildNamed(name) is not { } child) return;
            node = child;
        }
        node.ResetChildren();
        node.IsExpanded = true;
    }

    /// <summary>The nodes from the tree's top down to <paramref name="node"/> — the rows the tree opens through to show it;
    /// none when the node is not in the tree.</summary>
    public IReadOnlyList<RegistryTreeNode> TrailTo(RegistryTreeNode node)
    {
        if (TreeRoots.FirstOrDefault() is not { } at) return [];
        var trail = new List<RegistryTreeNode> { at };
        foreach (var name in node.Key.NamesBelow(_base))
        {
            if (at.ChildNamed(name) is not { } child) return [];
            trail.Add(at = child);
        }
        return trail;
    }

    // ── Down-only path resolution for the AI tools ───────────────────────────────
    /// <summary>Resolves a tool-supplied path relative to the current key, refusing any move at or
    /// above the current node ("navigate down, not up").</summary>
    public bool TryResolveDown(string? relative, out string subPath, out string error)
    {
        subPath = CurrentSubPath; error = "";
        if (string.IsNullOrWhiteSpace(relative)) return true;

        var rel = relative.Replace('/', '\\').Trim('\\');
        if (rel.Contains("..") ||
            rel.Contains(':') ||
            RegistryRoot.All.Any(r => rel.StartsWith(r.Token, StringComparison.OrdinalIgnoreCase)
                                   || rel.StartsWith(r.DisplayName, StringComparison.OrdinalIgnoreCase)))
        {
            error = "Only downward, relative paths are allowed (no '..', drive letters, or hive names).";
            return false;
        }
        subPath = Current.Child(rel).SubPath;
        return true;
    }

    // ── IPageViewModel ───────────────────────────────────────────────────────────
    public string GetContext()
    {
        var subKeys = RegistryKeyReader.SubKeyCount(Current);
        var sb = new StringBuilder(
            $"Registry — at '{CurrentKeyPath}' ({subKeys} subkey{(subKeys == 1 ? "" : "s")}, " +
            $"{Values.Count} value{(Values.Count == 1 ? "" : "s")}).");
        if (SelectedValue is not null)
            sb.Append($" Selected value: {SelectedValue.Name} ({SelectedValue.TypeLabel}).");
        return sb.ToString();
    }

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        new RegistryListSubkeysTool(this),
        new RegistryGetValuesTool(this),
        new RegistrySetValueTool(this),
        new RegistryInsertValueTool(this),
    ];

    public string? GetSecurityContext() => CurrentKeyPath;

    public ContextSecurityRisk GetContextSecurityRisk() =>
        CurrentRoot == RegistryRoot.CurrentUser ? ContextSecurityRisk.Medium : ContextSecurityRisk.High;

    // ── Input prompt ─────────────────────────────────────────────────────────────
    // In-tab on purpose: REG_MULTI_SZ data is edited one string per line and the shell's prompt is
    // single-line, so this is a small form in the tab's ModalCard rather than a shell question (arch review
    // §E1). Deletes ask the shell's confirmation. The request owns the edited value and its one-shot OK /
    // Cancel; null until the first prompt.
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmOneLinePromptCommand))]
    private PromptRequest? _inputPrompt;

    /// <summary>Whether the open prompt edits several lines — a REG_MULTI_SZ, one string per line — so Enter starts a new
    /// line and OK finishes. Every other prompt is one line, and Enter is OK.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmOneLinePromptCommand))]
    private bool _isInputPromptMultiline;

    /// <summary>Enter in the prompt: OK for a one-line answer. It can't run while the prompt edits several lines, so there
    /// Enter is the text box's own — a new line.</summary>
    [RelayCommand(CanExecute = nameof(CanConfirmOneLinePrompt))]
    private void ConfirmOneLinePrompt() => InputPrompt?.ConfirmCommand.Execute(null);

    private bool CanConfirmOneLinePrompt() => InputPrompt is { IsOpen: true } && !IsInputPromptMultiline;

    public void ShowInputPrompt(string title, string label, string initialValue,
                                Action<string> onConfirm, Action onCancel, bool multiline = false)
    {
        InputPrompt?.CancelCommand.Execute(null);   // a new question answers an open one Cancel, as the shell's does
        IsInputPromptMultiline = multiline;
        InputPrompt = new PromptRequest(title, label, initialValue, onConfirm, onCancel);
        // Answered, the prompt closes, and Enter is no longer its OK.
        InputPrompt.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PromptRequest.IsOpen)) ConfirmOneLinePromptCommand.NotifyCanExecuteChanged();
        };
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
    }
}
