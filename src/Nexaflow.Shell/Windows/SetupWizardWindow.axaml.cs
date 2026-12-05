using Avalonia.Controls;

using Nexaflow.Shell.Controls;
using Nexaflow.Shell.Themes;
using Nexaflow.Shell.ViewModels;

namespace Nexaflow.Shell.Windows;

/// <summary>
/// The first-run and after-update setup, shown before any shell window when there is something to set up
/// (<see cref="SetupWizardViewModel.Build"/>). Closing it — Finish, Skip, or the window's own close — always lets the app go on
/// starting; the steps already committed persist either way.
/// </summary>
public partial class SetupWizardWindow : Window
{
    /// <summary>For the XAML previewer, which constructs a window without a session.</summary>
    public SetupWizardWindow()
    {
        InitializeComponent();
        ShellTextOptions.ApplyTo(this);
    }

    public SetupWizardWindow(SetupWizardViewModel viewModel) : this()
    {
        TextClipboarding.Offer(this);
        DataContext = viewModel;

        viewModel.Finished += (_, _) => Close();
        Closed             += (_, _) => viewModel.ReleaseResources();   // the window's own close included
    }
}
