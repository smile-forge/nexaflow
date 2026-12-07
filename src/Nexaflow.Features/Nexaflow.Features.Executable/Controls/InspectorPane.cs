using System;
using Avalonia.Automation.Peers;
using Avalonia.Controls;

namespace Nexaflow.Features.Executable.Controls;

/// <summary>
/// A pane of the inspector that UI Automation can find by its id — the dependency detail pane, say. A content control on its own is
/// a group outside the automation tree's control view, where a lookup by id never sees it; this one says it is a pane. Drawn as a
/// content control is.
/// </summary>
public sealed class InspectorPane : ContentControl
{
    protected override Type StyleKeyOverride => typeof(ContentControl);

    protected override AutomationPeer OnCreateAutomationPeer() => new InspectorPaneAutomationPeer(this);

    private sealed class InspectorPaneAutomationPeer(InspectorPane owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}
