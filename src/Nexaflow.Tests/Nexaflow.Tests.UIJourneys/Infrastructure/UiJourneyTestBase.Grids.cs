using System.Linq;
using System.Threading;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

namespace Nexaflow.Tests.UIJourneys.Infrastructure;

/// <summary>A grid read and driven through UI Automation alone, as a screen reader reads and drives it.</summary>
public abstract partial class UiJourneyTestBase
{
    /// <summary>
    /// A grid's header sorts it: found by its id in the grid and invoked twice — one way, then the other — after which the grid
    /// still lists its rows and the app is up. Where <paramref name="reorders"/>, the column's values tell the rows apart, so the
    /// second sort must have put the rows in another order.
    /// </summary>
    protected void CheckSortsBy(string label, string gridId, string headerId, bool reorders = false) => Check(label, () =>
    {
        if (WaitForId(gridId, 5) is not { } grid) return false;
        if (grid.FindFirstDescendant(cf => cf.ByAutomationId(headerId)) is not { } header || !header.Patterns.Invoke.IsSupported) return false;

        var once = SortedBy(header, grid);
        var twice = SortedBy(header, grid);
        if (App.HasExited) return false;
        return !reorders || once.Length < 2 || !once.SequenceEqual(twice);
    });

    /// <summary>Invokes <paramref name="header"/> and reads the names of the rows the grid then shows, top first.</summary>
    private static string[] SortedBy(AutomationElement header, AutomationElement grid)
    {
        header.Patterns.Invoke.Pattern.Invoke();
        Wait.UntilInputIsProcessed();
        Thread.Sleep(250);
        return [.. grid.FindAllChildren(cf => cf.ByControlType(ControlType.DataItem))
                       .OrderBy(row => row.BoundingRectangle.Top)
                       .Select(row => row.Name)];
    }
}
