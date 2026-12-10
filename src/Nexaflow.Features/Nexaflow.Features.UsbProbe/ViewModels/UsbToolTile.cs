using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.UsbProbe.Models;
using Nexaflow.Icons;
using Nexaflow.Interaction;
using Nexaflow.Interaction.Tree;
using Nexaflow.IO.Usb.Browsing;
using Nexaflow.IO.Usb.Tools;

namespace Nexaflow.Features.UsbProbe.ViewModels;

/// <summary>A tile on the Live tools tab: a tool, or what no tool covers. Wide ones take a row of their own.</summary>
public abstract class UsbTile : ObservableObject
{
    public abstract bool IsWide { get; }
}

/// <summary>
/// One live tool on the device page: the tool, the tile around it, and when it runs. A tool runs while its tile is open
/// and the Live tools tab is in view; collapsing the tile or leaving the tab stops what is live in it.
/// </summary>
public sealed partial class UsbToolTile : UsbTile, IDisposable
{
    readonly CancellationTokenSource _lifetime = new();
    bool _inView, _running;

    public UsbToolTile(IUsbTool tool, string? functionName, bool expanded)
    {
        Tool = tool;
        FunctionName = functionName;
        _isExpanded = expanded;
    }

    public IUsbTool Tool { get; }
    public string Key => Tool.Key;
    public override bool IsWide => Tool.Size == UsbToolSize.Wide;

    /// <summary>The function the tool works through, as the Interfaces tab names it — only on a device with several.</summary>
    public string? FunctionName { get; }

    [ObservableProperty] private bool _isExpanded;

    /// <summary>Why the tool could not start, shown in the tile instead of its content.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => Error is not null;

    partial void OnIsExpandedChanged(bool value) => Sync();

    /// <summary>The page says whether the tile can be seen: the page is shown and the Live tools tab is the one open.</summary>
    internal void SetInView(bool inView)
    {
        _inView = inView;
        Sync();
    }

    void Sync()
    {
        bool run = _inView && IsExpanded && !_lifetime.IsCancellationRequested;
        if (run == _running) return;
        _running = run;
        if (run) _ = ActivateAsync();
        else Tool.Deactivate();
    }

    async Task ActivateAsync()
    {
        try
        {
            Error = null;
            await Tool.ActivateAsync(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Error = e.Message;
        }
    }

    public void Dispose()
    {
        if (_lifetime.IsCancellationRequested) return;
        _lifetime.Cancel();
        Tool.Dispose();
        _lifetime.Dispose();
    }
}

/// <summary>The last tile on the Live tools tab: everything on the device no tool reached, and why.</summary>
public sealed class UsbUncoveredTile(IReadOnlyList<UsbUncoveredFunction> functions) : UsbTile
{
    public IReadOnlyList<UsbUncoveredFunction> Functions { get; } = functions;

    public override bool IsWide => true;
}

/// <summary>
/// A configuration, interface association, interface or endpoint in the Interfaces tab's tree, under what holds it. Every
/// node starts open: a device's structure is a few dozen places, read at a glance.
/// </summary>
public sealed partial class UsbStructureNode : ObservableObject, ITreeNode, IClipboardText
{
    public UsbStructureNode(UsbLocation location)
    {
        Location = location;
        Children.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasChildren));
    }

    public string ClipboardText => $"{Path}\t{Name}\t{Summary}";
    public UsbLocation Location { get; }
    public string Path => Location.Path;
    public IconRef Icon => UsbIcons.Of(Location);
    public string Name => Location.Name;
    public string Summary => Location.Summary;

    public ObservableCollection<UsbStructureNode> Children { get; } = [];

    IReadOnlyList<ITreeNode> ITreeNode.Children => Children;

    public bool HasChildren => Children.Count > 0;

    [ObservableProperty] private bool _isExpanded = true;

    /// <summary>This node and every one beneath it, in the order the tree shows them.</summary>
    public IEnumerable<UsbStructureNode> SelfAndBeneath() => Children.SelectMany(c => c.SelfAndBeneath()).Prepend(this);
}
