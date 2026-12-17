using System.Globalization;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Nodes;

internal partial class PeerNode
{
    /// <summary>The framework UI Automation names for every element of an Avalonia window.</summary>
    private const string FrameworkId = "Avalonia";

    /// <summary>
    /// <paramref name="property"/> of the peer, in the form UI Automation reads it; null for a property the peer has no say in,
    /// which UI Automation then answers from the hosting window or its defaults. The properties Avalonia's bridge answers, each
    /// from the same peer member.
    /// </summary>
    private object? PropertyValue(UiaProperty property)
    {
        var peer = Peer;

        return property switch
        {
            UiaProperty.AcceleratorKey => peer.GetAcceleratorKey(),
            UiaProperty.AccessKey => peer.GetAccessKey(),
            UiaProperty.AutomationId => peer.GetAutomationId(),
            UiaProperty.ClassName => peer.GetClassName(),
            UiaProperty.ClickablePoint => ClickablePoint(),
            UiaProperty.ControlType => (int)UiaTranslation.ControlType(peer.GetAutomationControlType()),
            UiaProperty.Culture => CultureInfo.CurrentCulture.LCID,
            UiaProperty.FrameworkId => FrameworkId,
            UiaProperty.HasKeyboardFocus => peer.HasKeyboardFocus(),
            UiaProperty.IsContentElement => peer.IsContentElement(),
            UiaProperty.IsControlElement => peer.IsControlElement(),
            UiaProperty.IsEnabled => peer.IsEnabled(),
            UiaProperty.IsKeyboardFocusable => peer.IsKeyboardFocusable(),
            UiaProperty.IsOffscreen => peer.IsOffscreen(),
            UiaProperty.ItemType => peer.GetItemType(),
            UiaProperty.ItemStatus => peer.GetItemStatus(),
            UiaProperty.LabeledBy => Window.NodeFor(peer.GetLabeledBy()),
            UiaProperty.LocalizedControlType => peer.GetLocalizedControlType(),
            UiaProperty.Name => peer.GetName(),
            UiaProperty.HelpText => peer.GetHelpText(),
            UiaProperty.LandmarkType => UiaTranslation.Landmark(peer.GetLandmarkType()),
            UiaProperty.LocalizedLandmarkType => UiaTranslation.LocalizedLandmark(peer.GetLandmarkType()),
            UiaProperty.HeadingLevel => (int)UiaTranslation.HeadingLevel(peer.GetHeadingLevel()),
            UiaProperty.LiveSetting => (int)peer.GetLiveSetting(),
            UiaProperty.ProcessId => Environment.ProcessId,
            UiaProperty.RuntimeId => GetRuntimeId(),
            _ => null,
        };
    }

    /// <summary>The middle of the element on the screen, where a click lands on it; none for an element with no area.</summary>
    private double[]? ClickablePoint()
    {
        var bounds = ScreenBounds();

        return bounds.Width > 0 && bounds.Height > 0 ? [bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2] : null;
    }
}
