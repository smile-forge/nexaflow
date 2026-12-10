using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls.Primitives;
using Avalonia.Input;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// A tab of the shell's strip, which UI Automation can bring to the front as a click does. The strip lays its tabs out in a panel of its
/// own, not a list that selects, so the item's stock peer has nothing to select into: a screen reader's Select left the page where it
/// was. Styled as the theme's <see cref="TabStripItem"/>.
/// </summary>
internal sealed class ShellTabItem(Action activate) : TabStripItem
{
    protected override Type StyleKeyOverride => typeof(TabStripItem);

    /// <summary>Brings the tab's page to the front, as a click on it does.</summary>
    internal void Activate() => activate();

    protected override AutomationPeer OnCreateAutomationPeer() => new ShellTabItemAutomationPeer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsSelectedProperty)
            (ControlAutomationPeer.FromElement(this) as ShellTabItemAutomationPeer)?.SelectionChanged(change.GetNewValue<bool>());
    }

    /// <summary>Enter or Space on the tab the keyboard is on brings its page forward, as a click does.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Enter or Key.Space)) return;
        Activate();
        e.Handled = true;
    }
}

/// <summary>A shell tab as UI Automation sees it: a tab item that is selected while its page is in front, and that Select or Invoke
/// brings to the front.</summary>
internal sealed class ShellTabItemAutomationPeer(ShellTabItem owner) : ContentControlAutomationPeer(owner), ISelectionItemProvider, IInvokeProvider
{
    private new ShellTabItem Owner => (ShellTabItem)base.Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;

    protected override string GetClassNameCore() => nameof(TabStripItem);

    // A content control's peer stands aside as a mere container; a tab is a control in its own right, which UI Automation lists.
    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;

    internal void SelectionChanged(bool selected)
        => RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, !selected, selected);

    // ── Selection item ──

    public bool IsSelected => Owner.IsSelected;

    /// <summary>None: the strip is a panel, not a list that selects.</summary>
    public Avalonia.Automation.Provider.ISelectionProvider? SelectionContainer => null;

    public void Select() => Owner.Activate();

    public void AddToSelection() => Owner.Activate();

    /// <summary>Nothing: one tab is always in front, and none leaves it except by another coming forward.</summary>
    public void RemoveFromSelection() { }

    // ── Invoke ──

    public void Invoke() => Owner.Activate();
}
