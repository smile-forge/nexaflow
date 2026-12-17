using System.Runtime.Versioning;
using Nexaflow.Visuals.Avalonia.Automation.Windows;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>Screen readers answered through Windows UI Automation, by <see cref="AutomationBridge"/>.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsAccessibilityBridge : IAccessibilityBridge
{
    public void FollowEveryTopLevel() => AutomationBridge.FollowEveryTopLevel();
}
