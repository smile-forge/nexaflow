using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.IO.Network.Model;

namespace Nexaflow.Features.Network.ViewModels;

/// <summary>
/// One tab of the panel.
/// </summary>
/// <remarks>
/// Every tab is a list of facts, which falls out of what an action is: a ping establishes reachability and a round-trip
/// time, and those are facts of the same kind discovery produces. So a run report and a device history need no separate
/// shape — what differs is which facts, and whether the tab can be closed.
/// </remarks>
public sealed partial class PanelTab(string title, string note, bool canClose, Action<PanelTab>? close = null)
    : ObservableObject
{
    public string Title { get; } = title;
    public string Note { get; } = note;
    public bool CanClose { get; } = canClose;

    /// <summary>The action whose result this tab shows, so a second run replaces it by what it is rather than by what it
    /// is called. Null for the discovery tab.</summary>
    public string? ActionId { get; init; }

    public ObservableCollection<FactRow> Rows { get; } = [];

    /// <summary>Shows <paramref name="facts"/> of <paramref name="node"/>, in place of whatever the tab showed.</summary>
    public void Show(DeviceNode node, IEnumerable<DeviceFact> facts)
    {
        Rows.Clear();
        foreach (var row in FactRow.Of(node, facts)) Rows.Add(row);
    }

    [RelayCommand]
    private void Close() => close?.Invoke(this);
}
