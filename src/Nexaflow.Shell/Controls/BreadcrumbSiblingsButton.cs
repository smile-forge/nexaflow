using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.VisualTree;

using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// The ▾ after a crumb: drops down the places beside the one the crumb names, and goes to the one picked — clicked, or chosen with
/// the arrow keys and Enter. They are read each time it is opened and never before, so a slow place costs nothing until it is asked,
/// and closing it lets go of a read still on its way.
/// </summary>
internal sealed class BreadcrumbSiblingsButton : Button
{
    private readonly BreadcrumbSegment _crumb;
    private readonly IReadOnlyList<IBreadcrumbDisplayFilter> _filters;
    private readonly Action<BreadcrumbSegment> _open;

    private readonly Border _popup = new() { Classes = { "popup" }, Padding = new Thickness(4), MinWidth = 180, MaxWidth = 420, MaxHeight = 360 };
    private CancellationTokenSource? _reading;

    /// <param name="crumb">The crumb it stands after, whose <see cref="BreadcrumbSegment.SiblingsReader"/> says what is beside it.</param>
    /// <param name="name">The crumb as it reads in full, for the button's own name.</param>
    /// <param name="filters">What restates each place listed, as it restates the crumbs.</param>
    /// <param name="open">Goes to the place picked.</param>
    public BreadcrumbSiblingsButton(BreadcrumbSegment crumb, string name, IReadOnlyList<IBreadcrumbDisplayFilter> filters, Action<BreadcrumbSegment> open)
    {
        _crumb   = crumb;
        _filters = filters;
        _open    = open;

        var chevron = new TextBlock { Text = "▾", FontSize = 9, Margin = new Thickness(3, 1), VerticalAlignment = VerticalAlignment.Center };
        chevron.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        Classes.Add("ribbon");
        Padding = new Thickness(0);
        Content = chevron;

        var says = Str.Format("Shell.Breadcrumb.SiblingsFormat", name);
        ToolTip.SetTip(this, says);
        AutomationProperties.SetName(this, says);
        AutomationProperties.SetAutomationId(this, "Breadcrumb_Siblings");

        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Content = _popup };
        flyout.Opened += (_, _) => _ = ShowSiblingsAsync();
        flyout.Closed += (_, _) => _reading?.Cancel();
        Flyout = flyout;
    }

    /// <summary>Drawn as the button it is.</summary>
    protected override Type StyleKeyOverride => typeof(Button);

    private async Task ShowSiblingsAsync()
    {
        _reading?.Cancel();
        var reading = _reading = new CancellationTokenSource();
        _popup.Child = Said("Shell.Breadcrumb.ReadingSiblings");

        IReadOnlyList<BreadcrumbSegment> siblings;
        try { siblings = _crumb.SiblingsReader is { } read ? await read(reading.Token) : []; }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { siblings = []; }   // gone or refused: there is nothing to offer
        if (reading.IsCancellationRequested) return;

        if (siblings.Count == 0) { _popup.Child = Said("Shell.Breadcrumb.NoSiblings"); return; }

        var list = ListOf(siblings);
        _popup.Child = list;
        FocusChosen(list);
    }

    /// <summary>The places as a list, the crumb's own chosen in it, so the arrow keys start from where the reader is.</summary>
    private ListBox ListOf(IReadOnlyList<BreadcrumbSegment> siblings)
    {
        var list = new ListBox
        {
            Classes       = { "plain" },
            ItemsSource   = siblings.Select(sibling => BreadcrumbDrawing.Compose(sibling, _filters).Text).ToList(),
            SelectedIndex = siblings.ToList().FindIndex(sibling => string.Equals(sibling.Path, _crumb.Path, StringComparison.OrdinalIgnoreCase)),
        };
        AutomationProperties.SetAutomationId(list, "Breadcrumb_SiblingList");

        list.Tapped += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } row) Pick(list.IndexFromContainer(row));
        };
        // A row marks Enter handled once it has selected itself on it, so the list hears handled ones too.
        list.AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Enter) Pick(list.SelectedIndex); }, RoutingStrategies.Bubble, handledEventsToo: true);
        return list;

        void Pick(int index)
        {
            if (index < 0 || index >= siblings.Count) return;
            Flyout?.Hide();
            _open(siblings[index]);
        }
    }

    /// <summary>Puts the keyboard on the chosen row, or the first, once the list has laid its rows out.</summary>
    private static void FocusChosen(ListBox list)
    {
        var index = Math.Max(0, list.SelectedIndex);
        list.UpdateLayout();
        list.ScrollIntoView(index);
        list.ContainerFromIndex(index)?.Focus(NavigationMethod.Directional);
    }

    private static TextBlock Said(string key)
    {
        var words = new TextBlock { Text = Str.Get(key), FontSize = 12, Margin = new Thickness(8, 4) };
        words.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
        return words;
    }
}
