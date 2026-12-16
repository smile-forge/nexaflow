using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;

/// <summary>
/// The sink a real window's elements tell: UIAutomationCore itself. An event UI Automation fails to take is dropped — there is no
/// one to report it to, and the change it described has already happened.
/// </summary>
internal sealed class UiaCoreEvents : IUiaEventSink
{
    /// <summary>The one sink; UIAutomationCore keeps no state per window for it.</summary>
    public static UiaCoreEvents Instance { get; } = new();

    private UiaCoreEvents()
    {
    }

    /// <inheritdoc/>
    public bool IsListening => UiaCore.UiaClientsAreListening();

    /// <inheritdoc/>
    public void RaiseAutomationEvent(ElementNode node, UiaEvent eventId) => UiaCore.UiaRaiseAutomationEvent(node, (int)eventId);

    /// <inheritdoc/>
    public void RaisePropertyChanged(ElementNode node, UiaProperty property, object? oldValue, object? newValue) =>
        UiaCore.UiaRaiseAutomationPropertyChangedEvent(node, (int)property, oldValue, newValue);

    /// <inheritdoc/>
    public void RaiseStructureChanged(ElementNode node, StructureChangeType change)
    {
        var id = node.GetRuntimeId();
        UiaCore.UiaRaiseStructureChangedEvent(node, change, id, id?.Length ?? 0);
    }

    /// <inheritdoc/>
    public void Disconnect(ElementNode node) => UiaCore.UiaDisconnectProvider(node);
}
