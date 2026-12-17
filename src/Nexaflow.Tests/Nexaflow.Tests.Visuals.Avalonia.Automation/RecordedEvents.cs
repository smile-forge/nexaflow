using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>A sink that, in place of UIAutomationCore, writes down everything a bridged window tells it, in order.</summary>
internal sealed class RecordedEvents : IUiaEventSink
{
    /// <summary>One thing told: what kind, about which element, and its particulars.</summary>
    public sealed record Told(string Kind, ElementNode Node, int Id = 0, object? OldValue = null, object? NewValue = null);

    public List<Told> Heard { get; } = [];

    public bool IsListening { get; set; } = true;

    public void RaiseAutomationEvent(ElementNode node, UiaEvent eventId) => Heard.Add(new("event", node, (int)eventId));

    public void RaisePropertyChanged(ElementNode node, UiaProperty property, object? oldValue, object? newValue) =>
        Heard.Add(new("property", node, (int)property, oldValue, newValue));

    public void RaiseStructureChanged(ElementNode node, StructureChangeType change) => Heard.Add(new("structure", node, (int)change));

    public void Disconnect(ElementNode node) => Heard.Add(new("disconnect", node));

    /// <summary>The events of <paramref name="eventId"/> told, in order.</summary>
    public IEnumerable<Told> Events(UiaEvent eventId) => Heard.Where(told => told.Kind == "event" && told.Id == (int)eventId);

    /// <summary>The changes of <paramref name="property"/> told, in order.</summary>
    public IEnumerable<Told> Changes(UiaProperty property) => Heard.Where(told => told.Kind == "property" && told.Id == (int)property);
}
