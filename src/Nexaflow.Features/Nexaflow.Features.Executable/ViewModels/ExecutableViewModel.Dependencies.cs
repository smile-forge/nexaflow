using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Executable.Models;
using Nexaflow.Features.Executable.Services;
using Nexaflow.IO.Common;
using Nexaflow.IO.Pe;
using Nexaflow.Markdown.Binding;
using Nexaflow.Localization;

namespace Nexaflow.Features.Executable.ViewModels;

/// <summary>
/// The dependency tab. The walk opens and parses every module it resolves, so it never runs until
/// the tab is actually looked at.
/// </summary>
public sealed partial class ExecutableViewModel
{
    [ObservableProperty] private string _dependencyMarkdown = string.Empty;
    [ObservableProperty] private bool   _dependenciesLoading;
    [ObservableProperty] private string _dependencySummary = string.Empty;

    /// <summary>
    /// Diagram or tree, one at a time. They show the same graph, and splitting the width between
    /// them left both too cramped to read — so it is a toggle rather than two panes.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDependencyDiagram))]
    private bool _showDependencyTree;

    public bool ShowDependencyDiagram => !ShowDependencyTree;

    public ObservableCollection<InspectorNode> DependencyNodes { get; } = [];

    private void EnsureDependencies()
    {
        if (_dependenciesRequested || _report is null) return;
        _dependenciesRequested = true;

        Dependencies.Walk();
    }

    /// <summary>
    /// The diagram the viewport shows, written in Mermaid alone: one binding, to the graph as far as the reader has opened it. Alone,
    /// so it is laid out at its own size for the viewport to fit, rather than fitted to the width of a page.
    /// </summary>
    private const string BoundDependencies = "graph LR\n{{Dependencies}}\n";

    private BoundGraph<DependencyGraph>? _dependencies;

    /// <summary>
    /// The import graph, walked only as far as the reader has opened it — what the diagram is bound to
    /// (<c>{{Dependencies}}</c>). A chip pressed in the diagram opens a module here without passing through this view-model,
    /// and every walk that lands is published to the tree and the detail pane as well.
    /// </summary>
    public BoundGraph<DependencyGraph> Dependencies => _dependencies ??= Bound();

    private BoundGraph<DependencyGraph> Bound()
    {
        var graph = new BoundGraph<DependencyGraph>(Walk, DependencyMermaid.Build, StringComparer.OrdinalIgnoreCase);
        graph.Walked += (_, walked) => _ = _shell.RunOnUiAsync(() => PublishDependencies(walked));
        return graph;
    }

    /// <summary>
    /// One walk, as a task in the shell's activity area. The walk opens and parses every module it resolves; what it walks is
    /// only what the reader opened, so the graph only ever grows where they pointed.
    ///
    /// <para>
    /// Every walk starts here, whoever asked for one — the tab being looked at, a button, or a chip pressed in the diagram,
    /// which the renderer answers by telling the bound graph without passing through this view-model. So this is where the
    /// tab is told it is mapping, rather than each of those saying so for itself and the chip forgetting to.
    /// </para>
    /// </summary>
    private Task<DependencyGraph> Walk(IReadOnlySet<string> opened, CancellationToken ct)
    {
        var walked = new TaskCompletionSource<DependencyGraph>(TaskCreationOptions.RunContinuationsAsynchronously);
        ct.Register(() => walked.TrySetCanceled(ct));

        _ = _shell.RunOnUiAsync(() => DependenciesLoading = true);
        _shell.QueueBackgroundTask(new DependencyTask(this, opened, walked), ct: ct);

        return walked.Task;
    }

    private sealed class DependencyTask(ExecutableViewModel owner, IReadOnlySet<string> opened,
                                        TaskCompletionSource<DependencyGraph> walked) : IBackgroundTask
    {
        public string Description => Str.Format("Executable.Task.MappingFormat", owner.FileName);

        public async Task RunAsync(CancellationToken ct)
        {
            using var either = CancellationTokenSource.CreateLinkedTokenSource(ct, owner._cts.Token);
            string path = owner.FilePath;

            try
            {
                // MaxDepth stays as a runaway guard only; what actually gets walked is the set opened.
                walked.TrySetResult(await Task.Run(() => new DependencyWalker(maxDepth: 8).Walk(path, opened, either.Token), either.Token));
            }
            catch (OperationCanceledException)
            {
                walked.TrySetCanceled(either.Token);
                throw;
            }
            catch (Exception error)
            {
                walked.TrySetException(error);
                throw;
            }
        }
    }

    /// <summary>The walk behind the current diagram and tree, so a selection can be resolved back to
    /// the module it names.</summary>
    private DependencyGraph? _dependencyGraph;

    private void PublishDependencies(DependencyGraph graph)
    {
        DependenciesLoading = false;
        _dependencyGraph    = graph;
        DependencyMarkdown  = BoundDependencies;

        DependencyNodes.Clear();
        DependencyNodes.Add(DependencyRows.Tree(graph.Root));

        // A re-walk replaces every node, so the old selection is a dangling object; re-resolve it by
        // name, which is what the reader was actually pointing at.
        if (SelectedDependency is { } previous) SelectDependency(previous.Name);

        DependencySummary = DependencyRows.Summary(graph);
    }

    // ── The detail pane ───────────────────────────────────────────────────────

    /// <summary>
    /// The module the reader has picked out, in the diagram or in the tree. Both point at the same
    /// thing, so both feed the same pane rather than each growing an answer of its own.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDependencySelection))]
    [NotifyPropertyChangedFor(nameof(SelectedDependencyDetail))]
    [NotifyPropertyChangedFor(nameof(SelectedDependencyFunctionsCaption))]
    [NotifyPropertyChangedFor(nameof(SelectedDependencyIsRoot))]
    [NotifyPropertyChangedFor(nameof(SelectedDependencyIsNotRoot))]
    [NotifyPropertyChangedFor(nameof(SelectedDependencyName))]
    [NotifyPropertyChangedFor(nameof(SelectedDependencyFunctions))]
    private DependencyNode? _selectedDependency;

    public bool HasDependencySelection => SelectedDependency is not null;

    /// <summary>The picked module's name — empty, rather than missing, while nothing is picked and the pane is closed.</summary>
    public string SelectedDependencyName => SelectedDependency?.Name ?? string.Empty;

    /// <summary>What the picked module's importer uses of it — none while nothing is picked.</summary>
    public IReadOnlyList<string> SelectedDependencyFunctions => SelectedDependency?.ImportedFunctions ?? [];

    /// <summary>The one-line "what is this" under the module's name.</summary>
    public string SelectedDependencyDetail =>
        SelectedDependency is { } node ? DependencyRows.Describe(node, SelectedDependencyIsRoot) : string.Empty;

    /// <summary>True for the binary being inspected — the root of its own import tree, which nothing
    /// in this graph imports from.</summary>
    public bool SelectedDependencyIsRoot =>
        SelectedDependency is not null && ReferenceEquals(SelectedDependency, _dependencyGraph?.Root);

    /// <summary>Any module but the file already open, which is the one there is no point inspecting again.</summary>
    public bool SelectedDependencyIsNotRoot => SelectedDependency is not null && !SelectedDependencyIsRoot;

    /// <summary>What the function list is a list <i>of</i>.</summary>
    public string SelectedDependencyFunctionsCaption =>
        SelectedDependency is { } node ? DependencyRows.FunctionsCaption(node, SelectedDependencyIsRoot) : string.Empty;

    /// <summary>Jumps to the tab that does have the root's function detail.</summary>
    [RelayCommand]
    private void ShowImportsSection() => SelectedSection = Sections.ImportsExports;

    [RelayCommand]
    private void OpenSelectedDependency()
    {
        if (SelectedDependency?.Path is { Length: > 0 } path) OpenDependency(path);
    }

    [RelayCommand]
    private void LocateSelectedDependency()
    {
        if (SelectedDependency is { } node) LocateByName(node.Name, node.Path, node.Kind == DependencyKind.ApiSet);
    }

    /// <summary>Picks out a module by name — the one thing the diagram and the tree agree on.</summary>
    public void SelectDependency(string? moduleName)
    {
        SelectedDependency = moduleName is null || _dependencyGraph is null
            ? null
            : DependencyRows.Find(_dependencyGraph, moduleName);
    }

    /// <summary>
    /// Opens the module <paramref name="moduleName"/> names in an inspector tab of its own — what two presses on a node
    /// of the diagram come to, the page having decided that is what they mean. True where there was a module to open:
    /// an API set, one the loader could not find and one already drawn further up have no file to inspect.
    /// </summary>
    public bool OpenModule(string? moduleName)
    {
        if (moduleName is not { Length: > 0 } || _dependencyGraph is null) return false;

        return DependencyRows.Find(_dependencyGraph, moduleName) is { } node && OpenDependency(node.Path);
    }

    /// <summary>
    /// Opens up one module. Walks again rather than grafting onto the existing graph: the walk already owns cycle detection and
    /// the shared-module rules, and walking again is cheap next to keeping a second, subtly different merge path correct.
    /// </summary>
    public void ExpandModule(string moduleName)
    {
        if (string.IsNullOrWhiteSpace(moduleName) || IsModuleExpanded(moduleName)) return;

        Dependencies.Expand(moduleName, open: true);
    }

    /// <summary>
    /// Raised when the diagram should forget where the reader had got to — what they had opened,
    /// selected and zoomed to. Only "collapse all" means that; a refresh keeps its expansions and so
    /// should keep the view with them.
    /// </summary>
    public event Action? DependencyViewResetRequested;

    /// <summary>Collapses everything back to the root's immediate imports.</summary>
    [RelayCommand]
    private void CollapseDependencies()
    {
        DependencyNodes.Clear();
        DependencyMarkdown = string.Empty;
        SelectedDependency = null;
        DependencyViewResetRequested?.Invoke();

        if (_report is null) return;

        _dependenciesRequested = true;
        Dependencies.Reset();
    }

    /// <summary>Closes one module back up, leaving the rest of the graph as it is.</summary>
    public void CollapseModule(string moduleName)
    {
        if (string.IsNullOrWhiteSpace(moduleName) || !IsModuleExpanded(moduleName)) return;

        Dependencies.Expand(moduleName, open: false);
    }

    /// <summary>Whether a module is currently opened up — the state a +/− affordance reflects.</summary>
    public bool IsModuleExpanded(string moduleName) => Dependencies.Opened.Contains(moduleName);

    [RelayCommand]
    private void ExpandModuleNode(InspectorNode? node)
    {
        if (node?.Payload is DependencyNode { CanExpand: true } dependency)
            ExpandModule(dependency.Name);
    }

    [RelayCommand]
    private void CollapseModuleNode(InspectorNode? node)
    {
        if (node?.Payload is DependencyNode { IsExpanded: true } dependency)
            CollapseModule(dependency.Name);
    }

    /// <summary>
    /// What a double-press on a tree row means. In the tree the "+" marker is only text, so it needs a gesture of its own: a module
    /// that has not been opened up is expanded, and one that already is is inspected — what the diagram's chip and node body do.
    /// </summary>
    public void ActivateDependencyNode(InspectorNode? node)
    {
        if (node?.Payload is not DependencyNode dependency) return;

        if (dependency.CanExpand) ExpandModule(dependency.Name);
        else                      OpenDependency(dependency.Path);
    }

    /// <summary>Walks again from scratch, keeping whatever is currently opened.</summary>
    [RelayCommand]
    private void RefreshDependencies()
    {
        DependencyNodes.Clear();
        DependencyMarkdown = string.Empty;

        if (_report is null) return;

        _dependenciesRequested = true;
        Dependencies.Walk();
    }

    /// <summary>Why a dependency is looked for on the disk directly: it is where Windows' loader would find it, this machine's folders.</summary>
    private const string LoaderSearch = "a DLL where the Windows loader's search order finds it, in this machine's folders";

    /// <summary>
    /// A clicked mermaid node, or a double-clicked tree row: open that dependency in its own
    /// inspector tab. The new page builds its own breadcrumbs from the path, so the trail back to
    /// the module's folder comes for free.
    /// </summary>
    [LocalDiskOnly(LoaderSearch)]
    public bool OpenDependency(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return false;
        if (string.Equals(path, FilePath, StringComparison.OrdinalIgnoreCase)) return true;

        _shell.OpenTab(ExecutableTabRegistration.StaticPageKind,
                       new Dictionary<string, string> { ["path"] = path });
        return true;
    }

    [RelayCommand]
    private void OpenDependencyNode(InspectorNode? node)
    {
        if (node?.Payload is DependencyNode dependency) OpenDependency(dependency.Path);
    }

    /// <summary>
    /// Opens a file-browser tab at the folder an imported module would actually load from, resolved
    /// through the same loader search order the dependency walk uses. Handed to the shell's object
    /// dispatch, so the file-system feature claims it and this one stays ignorant of it.
    /// </summary>
    [RelayCommand]
    private void LocateModule(InspectorNode? node)
    {
        switch (node?.Payload)
        {
            case PeImportModule module: LocateByName(module.Name, null, module.IsApiSet); break;
            case DependencyNode depend: LocateByName(depend.Name, depend.Path, depend.Kind == DependencyKind.ApiSet); break;
        }
    }

    /// <summary>Opens the folder a module would actually load from, resolved through the same loader
    /// search order the walk uses.</summary>
    [LocalDiskOnly(LoaderSearch)]
    private void LocateByName(string name, string? knownPath, bool isApiSet)
    {
        if (isApiSet)
        {
            _shell.ShowNotification(
                Str.Format("Executable.Deps.ApiSetNoticeFormat", name));
            return;
        }

        string? resolved = knownPath is { Length: > 0 }
            ? knownPath
            : DependencyWalker.Resolve(name, Path.GetDirectoryName(FilePath));

        if (resolved is null || !File.Exists(resolved))
        {
            _shell.ShowError(Str.Format("Executable.Deps.NotFoundFormat", name));
            return;
        }

        string? folder = Path.GetDirectoryName(resolved);
        if (folder is null || !_shell.HandleObject(folder))
            _shell.ShowError(Str.Format("Executable.Deps.OpenFolderFailedFormat", name));
    }
}
