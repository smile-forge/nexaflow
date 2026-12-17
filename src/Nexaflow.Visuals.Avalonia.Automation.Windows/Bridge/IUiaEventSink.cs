using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;

/// <summary>
/// Where a bridged window's elements tell UI Automation what changed, and are let go of. A window's own sink is UIAutomationCore
/// (<see cref="UiaCoreEvents"/>); every call comes on the UI thread.
/// </summary>
internal interface IUiaEventSink
{
    /// <summary>Whether any client is listening at all — when none is, nothing is worked out to be told.</summary>
    bool IsListening { get; }

    /// <summary>An event about <paramref name="node"/>: focus, text, a live region.</summary>
    void RaiseAutomationEvent(ElementNode node, UiaEvent eventId);

    /// <summary>One of <paramref name="node"/>'s properties changed, from <paramref name="oldValue"/> to <paramref name="newValue"/>.</summary>
    void RaisePropertyChanged(ElementNode node, UiaProperty property, object? oldValue, object? newValue);

    /// <summary>The tree beneath <paramref name="node"/> changed.</summary>
    void RaiseStructureChanged(ElementNode node, StructureChangeType change);

    /// <summary><paramref name="node"/> is gone: any client holding it is told so, and lets it go.</summary>
    void Disconnect(ElementNode node);
}
