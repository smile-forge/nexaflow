using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;

using Nexaflow.Localization;
using Nexaflow.Shell.Models;
using Nexaflow.Shell.ViewModels;

namespace Nexaflow.Shell.Controls.Ribbon;

/// <summary>
/// The ribbon: it owns its <see cref="RibbonViewModel"/>, draws the workspace's frame (the bevel, its accent, the selector), and the
/// strip of items (<see cref="RibbonBar"/>). The window hands it the runtime (for the pin handlers), the workspace (whose shared
/// layout it shows and follows), and what opening an item does.
/// </summary>
public partial class RibbonControl : UserControl
{
    public RibbonViewModel ViewModel { get; } = new();

    public static readonly StyledProperty<WorkspaceRuntime?> RuntimeProperty =
        AvaloniaProperty.Register<RibbonControl, WorkspaceRuntime?>(nameof(Runtime));

    public static readonly StyledProperty<Workspace?> WorkspaceProperty =
        AvaloniaProperty.Register<RibbonControl, Workspace?>(nameof(Workspace));

    public static readonly StyledProperty<ObservableCollection<Workspace>?> WorkspacesProperty =
        AvaloniaProperty.Register<RibbonControl, ObservableCollection<Workspace>?>(nameof(Workspaces));

    public static readonly StyledProperty<ICommand?> SelectWorkspaceCommandProperty =
        AvaloniaProperty.Register<RibbonControl, ICommand?>(nameof(SelectWorkspaceCommand));

    public static readonly StyledProperty<ICommand?> ConfigureWorkspaceCommandProperty =
        AvaloniaProperty.Register<RibbonControl, ICommand?>(nameof(ConfigureWorkspaceCommand));

    public static readonly StyledProperty<ICommand?> NewWorkspaceCommandProperty =
        AvaloniaProperty.Register<RibbonControl, ICommand?>(nameof(NewWorkspaceCommand));

    public static readonly StyledProperty<ICommand?> UseTabsetAsDefaultCommandProperty =
        AvaloniaProperty.Register<RibbonControl, ICommand?>(nameof(UseTabsetAsDefaultCommand));

    public static readonly StyledProperty<bool> CanSwitchWorkspaceProperty =
        AvaloniaProperty.Register<RibbonControl, bool>(nameof(CanSwitchWorkspace), defaultValue: true);

    public static readonly StyledProperty<ICommand?> OpenPageCommandProperty =
        AvaloniaProperty.Register<RibbonControl, ICommand?>(nameof(OpenPageCommand));

    public static readonly StyledProperty<ICommand?> OpenPageInNewWindowCommandProperty =
        AvaloniaProperty.Register<RibbonControl, ICommand?>(nameof(OpenPageInNewWindowCommand));

    public static readonly StyledProperty<IShellServices?> ShellProperty =
        AvaloniaProperty.Register<RibbonControl, IShellServices?>(nameof(Shell));

    /// <summary>The active runtime — its pin handlers say what besides a tab may be pinned.</summary>
    public WorkspaceRuntime? Runtime
    {
        get => GetValue(RuntimeProperty);
        set => SetValue(RuntimeProperty, value);
    }

    /// <summary>The active workspace — its shared ribbon layout, followed live.</summary>
    public Workspace? Workspace
    {
        get => GetValue(WorkspaceProperty);
        set => SetValue(WorkspaceProperty, value);
    }

    public ObservableCollection<Workspace>? Workspaces
    {
        get => GetValue(WorkspacesProperty);
        set => SetValue(WorkspacesProperty, value);
    }

    public ICommand? SelectWorkspaceCommand
    {
        get => GetValue(SelectWorkspaceCommandProperty);
        set => SetValue(SelectWorkspaceCommandProperty, value);
    }

    public ICommand? ConfigureWorkspaceCommand
    {
        get => GetValue(ConfigureWorkspaceCommandProperty);
        set => SetValue(ConfigureWorkspaceCommandProperty, value);
    }

    public ICommand? NewWorkspaceCommand
    {
        get => GetValue(NewWorkspaceCommandProperty);
        set => SetValue(NewWorkspaceCommandProperty, value);
    }

    public ICommand? UseTabsetAsDefaultCommand
    {
        get => GetValue(UseTabsetAsDefaultCommandProperty);
        set => SetValue(UseTabsetAsDefaultCommandProperty, value);
    }

    public bool CanSwitchWorkspace
    {
        get => GetValue(CanSwitchWorkspaceProperty);
        set => SetValue(CanSwitchWorkspaceProperty, value);
    }

    /// <summary>Opens an item's page.</summary>
    public ICommand? OpenPageCommand
    {
        get => GetValue(OpenPageCommandProperty);
        set => SetValue(OpenPageCommandProperty, value);
    }

    /// <summary>Opens an item's page in a new window.</summary>
    public ICommand? OpenPageInNewWindowCommand
    {
        get => GetValue(OpenPageInNewWindowCommandProperty);
        set => SetValue(OpenPageInNewWindowCommandProperty, value);
    }

    /// <summary>The workspace's shell services: a rename's prompt and a delete's question are asked through the window.</summary>
    public IShellServices? Shell
    {
        get => GetValue(ShellProperty);
        set => SetValue(ShellProperty, value);
    }

    public RibbonControl()
    {
        InitializeComponent();
        ViewModel.FlashItem = item => RibbonBarControl.FlashItem(item);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RuntimeProperty) ViewModel.SetRuntime(Runtime);
        else if (change.Property == WorkspaceProperty) ViewModel.SetWorkspace(Workspace);
    }

    /// <summary>An item pressed: its page opened, or its own command run.</summary>
    internal void Run(RibbonItem item)
    {
        if (item.PageKind is not null)
        {
            if (OpenPageCommand?.CanExecute(item) == true) OpenPageCommand.Execute(item);
        }
        else item.Command?.Execute(null);
    }

    internal void RunInNewWindow(RibbonItem item)
    {
        if (OpenPageInNewWindowCommand?.CanExecute(item) == true) OpenPageInNewWindowCommand.Execute(item);
    }

    /// <summary>Removes an item once the user has said yes.</summary>
    internal void Delete(RibbonItem item)
        => Shell?.ShowConfirmation(
            Str.Get("Shell.Ribbon.Delete.Title"),
            string.IsNullOrEmpty(item.Label) ? Str.Get("Shell.Ribbon.Delete.AskUnnamed") : Str.Format("Shell.Ribbon.Delete.AskFormat", item.Label),
            () => ViewModel.Items.Remove(item),
            () => { });
}
