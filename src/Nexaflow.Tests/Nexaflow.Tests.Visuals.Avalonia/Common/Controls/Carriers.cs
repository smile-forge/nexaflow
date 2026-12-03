using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>Finding what carries an AutomationId in a control's own tree, as UI Automation would be asked for it.</summary>
internal static class Carriers
{
    public static Control? ById(Visual root, string id)
        => root.GetSelfAndVisualDescendants().OfType<Control>().FirstOrDefault(c => AutomationProperties.GetAutomationId(c) == id);

    public static Control Carrying(Visual root, string id)
        => ById(root, id) ?? throw new AssertFailedException($"no element carries {id}");
}
