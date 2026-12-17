using System.Runtime.InteropServices.Marshalling;
using Avalonia.Automation.Peers;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Bridge;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

/// <summary>
/// An element of a bridged window as UI Automation holds it: one peer of the window's automation tree, with an identity that
/// stays the element's for its life (its runtime id) and an end — once the window closes the element answers nothing, and says
/// it is gone.
/// </summary>
[GeneratedComClass]
internal abstract partial class ElementNode : IRawElementProviderSimple, IRawElementProviderFragment
{
    private static int s_lastId;

    private readonly AutomationPeer _peer;
    private readonly int[] _runtimeId;

    protected ElementNode(BridgedWindow window, AutomationPeer peer)
    {
        Window = window;
        _peer = peer;
        _runtimeId = [UiaCore.AppendRuntimeId, Interlocked.Increment(ref s_lastId)];
    }

    /// <summary>The window the element is of.</summary>
    public BridgedWindow Window { get; }

    /// <summary>The peer the element stands for; read on the UI thread, and refused once the element is gone.</summary>
    public AutomationPeer Peer => IsReleased ? throw UiaErrors.ElementGone() : _peer;

    /// <summary>Whether the element has been let go of.</summary>
    public bool IsReleased { get; private set; }

    /// <summary>The element let go of: it stops listening to its peer and answers nothing more. On the UI thread.</summary>
    public virtual void Release() => IsReleased = true;

    /// <inheritdoc/>
    public abstract ProviderOptions GetProviderOptions();

    /// <inheritdoc/>
    public abstract object? GetPatternProvider(int patternId);

    /// <inheritdoc/>
    public abstract object? GetPropertyValue(int propertyId);

    /// <inheritdoc/>
    public abstract IRawElementProviderSimple? GetHostRawElementProvider();

    /// <inheritdoc/>
    public abstract IRawElementProviderFragment? Navigate(NavigateDirection direction);

    /// <summary>
    /// The element's identity: UI Automation's append marker, then a number no other element of the process has had. The same
    /// array every time, which the marshaller copies.
    /// </summary>
    public virtual int[]? GetRuntimeId() => _runtimeId;

    /// <inheritdoc/>
    public abstract UiaRect GetBoundingRectangle();

    /// <summary>No element of an Avalonia window embeds another tree beside its own children.</summary>
    public IRawElementProviderSimple[]? GetEmbeddedFragmentRoots() => null;

    /// <inheritdoc/>
    public abstract void SetFocus();

    /// <inheritdoc/>
    public abstract IRawElementProviderFragmentRoot? GetFragmentRoot();
}
