using System.Collections.ObjectModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Nexaflow.Shell.Controls.Ribbon;

/// <summary>
/// The ribbon's left end: the workspace's colour and icon. A click lists the saved workspaces to move this window to; a right-click
/// configures this one, keeps the window's tabs as its startup tabs, or makes a new workspace from it. Neither opens while a modal
/// panel owns the window (<see cref="CanSwitch"/>).
/// </summary>
public partial class WorkspaceSelectorControl : UserControl
{
    public static readonly StyledProperty<Workspace?> CurrentWorkspaceProperty =
        AvaloniaProperty.Register<WorkspaceSelectorControl, Workspace?>(nameof(CurrentWorkspace));

    public static readonly StyledProperty<ObservableCollection<Workspace>?> WorkspacesProperty =
        AvaloniaProperty.Register<WorkspaceSelectorControl, ObservableCollection<Workspace>?>(nameof(Workspaces));

    public static readonly StyledProperty<ICommand?> SelectWorkspaceCommandProperty =
        AvaloniaProperty.Register<WorkspaceSelectorControl, ICommand?>(nameof(SelectWorkspaceCommand));

    public static readonly StyledProperty<bool> CanSwitchProperty =
        AvaloniaProperty.Register<WorkspaceSelectorControl, bool>(nameof(CanSwitch), defaultValue: true);

    public static readonly StyledProperty<ICommand?> ConfigureCommandProperty =
        AvaloniaProperty.Register<WorkspaceSelectorControl, ICommand?>(nameof(ConfigureCommand));

    public static readonly StyledProperty<ICommand?> NewWorkspaceCommandProperty =
        AvaloniaProperty.Register<WorkspaceSelectorControl, ICommand?>(nameof(NewWorkspaceCommand));

    public static readonly StyledProperty<ICommand?> UseTabsetAsDefaultCommandProperty =
        AvaloniaProperty.Register<WorkspaceSelectorControl, ICommand?>(nameof(UseTabsetAsDefaultCommand));

    public Workspace? CurrentWorkspace
    {
        get => GetValue(CurrentWorkspaceProperty);
        set => SetValue(CurrentWorkspaceProperty, value);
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

    /// <summary>True while switching is allowed: no modal panel is open.</summary>
    public bool CanSwitch
    {
        get => GetValue(CanSwitchProperty);
        set => SetValue(CanSwitchProperty, value);
    }

    /// <summary>Configures the current workspace.</summary>
    public ICommand? ConfigureCommand
    {
        get => GetValue(ConfigureCommandProperty);
        set => SetValue(ConfigureCommandProperty, value);
    }

    /// <summary>Makes a new workspace from the current one and configures it.</summary>
    public ICommand? NewWorkspaceCommand
    {
        get => GetValue(NewWorkspaceCommandProperty);
        set => SetValue(NewWorkspaceCommandProperty, value);
    }

    /// <summary>Keeps the window's tabs and panes as the workspace's startup tabs.</summary>
    public ICommand? UseTabsetAsDefaultCommand
    {
        get => GetValue(UseTabsetAsDefaultCommandProperty);
        set => SetValue(UseTabsetAsDefaultCommandProperty, value);
    }

    public WorkspaceSelectorControl() => InitializeComponent();

    private void OnTriggerClick(object? sender, RoutedEventArgs e)
    {
        // The selector toggles its list: a press while the list is open closes it.
        if (FlyoutBase.GetAttachedFlyout(TriggerButton) is { IsOpen: true } switcher) switcher.Hide();
        else if (CanSwitch) FlyoutBase.ShowAttachedFlyout(TriggerButton);
    }

    private void OnTriggerContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        // The menu takes the switcher's place rather than opening over it.
        FlyoutBase.GetAttachedFlyout(TriggerButton)?.Hide();
        if (!CanSwitch) e.Handled = true;
    }

    private void OnSwitchItemClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Workspace workspace }) return;
        SelectWorkspaceCommand?.Execute(workspace);
        FlyoutBase.GetAttachedFlyout(TriggerButton)?.Hide();
    }
}
