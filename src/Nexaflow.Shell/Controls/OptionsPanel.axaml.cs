using Avalonia.Controls;

namespace Nexaflow.Shell.Controls;

/// <summary>The Options overlay: every section's settings, edited on copies until Save. Everything it does is
/// <see cref="ViewModels.OptionsViewModel"/>'s.</summary>
public partial class OptionsPanel : UserControl
{
    public OptionsPanel() => InitializeComponent();
}
