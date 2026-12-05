using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// Hosts the selected Options section's own page (the view drawing its config) as an element UI Automation sees, so
/// <c>Options_CustomSection</c> can be found and a journey can tell a section's own page is showing.
/// </summary>
public sealed class OptionsSectionHost : ContentControl
{
    protected override Type StyleKeyOverride => typeof(ContentControl);

    protected override AutomationPeer OnCreateAutomationPeer() => new SectionPeer(this);

    private sealed class SectionPeer(OptionsSectionHost owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

        protected override bool IsContentElementCore() => true;

        protected override bool IsControlElementCore() => true;
    }
}
