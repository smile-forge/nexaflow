using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Nexaflow.Interaction;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Tables;

/// <summary>A row of the grids these tests show: words to name it and sort by, a number, and a kind.</summary>
internal sealed class GridItem(string name, int size, string kind = "file")
{
    public string Name { get; set; } = name;

    public int Size { get; set; } = size;

    public string Kind { get; set; } = kind;

    public override string ToString() => Name;
}

/// <summary>A grid in a themed, shown window, and the pointer and keys a reader would use on it.</summary>
internal sealed class NexaGridHarness
{
    public static readonly ISolidColorBrush Deep = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10));
    public static readonly ISolidColorBrush Surface = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));

    /// <summary>The wash under the pointer — its own token, which a theme whose lists are see-through makes see-through too.</summary>
    public static readonly ISolidColorBrush Hover = new SolidColorBrush(Color.FromRgb(0x24, 0x7E, 0x96));
    public static readonly ISolidColorBrush Surface2 = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30));
    public static readonly ISolidColorBrush Border = new SolidColorBrush(Color.FromRgb(0x40, 0x40, 0x40));
    public static readonly ISolidColorBrush Muted = new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50));
    public static readonly ISolidColorBrush Text = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60));
    public static readonly ISolidColorBrush Accent = new SolidColorBrush(Color.FromRgb(0x70, 0x70, 0x70));

    private NexaGridHarness(NexaGrid grid, Window window)
    {
        Grid = grid;
        Window = window;
    }

    public NexaGrid Grid { get; }

    public Window Window { get; }

    /// <summary><paramref name="count"/> rows named row0000…, sized by their index, in a grid of two columns.</summary>
    public static RangeObservableCollection<GridItem> Items(int count)
    {
        var items = new RangeObservableCollection<GridItem>();
        items.AddRange(Enumerable.Range(0, count).Select(i => new GridItem($"row{i:0000}", i, i % 2 == 0 ? "even" : "odd")));
        return items;
    }

    /// <summary>A grid over <paramref name="items"/> with a Name column (names the row, sorts, edits, two-way) and a Size column.</summary>
    public static void Run(IEnumerable items, Action<NexaGridHarness> test, Action<NexaGrid>? setUp = null, double width = 400, double height = 300)
        => AvaloniaSession.Run(() =>
        {
            var h = Show(items, setUp, width, height);
            try
            {
                test(h);
            }
            finally
            {
                h.Window.Close();
            }
        });

    /// <summary>As <see cref="Run"/>, for a test that waits on the clock: the session pumps the dispatcher while it awaits, so timers tick.</summary>
    public static void RunAsync(IEnumerable items, Func<NexaGridHarness, Task> test, Action<NexaGrid>? setUp = null)
        => AvaloniaSession.Run(async () =>
        {
            var h = Show(items, setUp, 400, 300);
            try
            {
                await test(h);
            }
            finally
            {
                h.Window.Close();
            }
            return true;
        });

    private static NexaGridHarness Show(IEnumerable items, Action<NexaGrid>? setUp, double width, double height)
    {
        // Motion off, so what a test reads is where a change lands, not a frame of its way there; a test of motion turns it on.
        MotionPolicy.Enabled = false;
        var grid = new NexaGrid { RowHeight = 20, SelectionMode = Nexaflow.Interaction.Grid.GridSelectionMode.Extended };
        grid.Columns.Add(new NexaGridTextColumn
        {
            Header = "Name", SortKey = nameof(GridItem.Name), NamesRow = true, IsEditable = true,
            Width = new GridLength(160), Text = new Binding(nameof(GridItem.Name)) { Mode = BindingMode.TwoWay },
        });
        grid.Columns.Add(new NexaGridTextColumn
        {
            Header = "Size", SortKey = nameof(GridItem.Size), Width = new GridLength(1, GridUnitType.Star),
            Text = new Binding(nameof(GridItem.Size)),
        });
        setUp?.Invoke(grid);
        grid.ItemsSource = items;

        var window = Themed.Window(grid, width, height);
        window.Resources["DeepBgBrush"] = Deep;
        window.Resources["SurfaceBrush"] = Surface;
        window.Resources["Surface2Brush"] = Surface2;
        window.Resources["Row.HoverBg"] = Hover;
        window.Resources["BorderBrush"] = Border;
        window.Resources["TextMutedBrush"] = Muted;
        window.Resources["TextBrush"] = Text;
        window.Resources["AccentBrush"] = Accent;
        window.Show();
        Themed.Settle(window);
        return new NexaGridHarness(grid, window);
    }

    public void Settle() => Themed.Settle(Window);

    /// <summary>The rows the grid has made and shows, top first.</summary>
    public NexaGridRow[] Rows => [.. Grid.RealizedRows.Where(r => r.IsVisible)];

    /// <summary>The rows any part of which is inside the grid's view.</summary>
    public NexaGridRow[] RowsInView()
    {
        var view = Grid.Scroller!;
        return [.. Rows.Where(r =>
        {
            var top = r.TranslatePoint(default, view)?.Y ?? double.NaN;
            return top + r.Bounds.Height > 0.5 && top < view.Bounds.Height - 0.5;
        })];
    }

    public NexaGridRow Row(int index) => Grid.RowAt(index) ?? throw new AssertFailedException($"row {index} is not made");

    public Point CentreOf(Visual visual) =>
        visual.TranslatePoint(new Point(visual.Bounds.Width / 2, visual.Bounds.Height / 2), Window) ?? throw new AssertFailedException("not on screen");

    public void Click(Visual visual, RawInputModifiers keys = RawInputModifiers.None) => ClickAt(CentreOf(visual), keys);

    public void ClickAt(Point at, RawInputModifiers keys = RawInputModifiers.None)
    {
        Window.MouseMove(at, keys);
        Window.MouseDown(at, MouseButton.Left, keys);
        Window.MouseUp(at, MouseButton.Left, keys);
        Settle();
    }

    public void DoubleClick(Visual visual)
    {
        var at = CentreOf(visual);
        Window.MouseDown(at, MouseButton.Left);
        Window.MouseUp(at, MouseButton.Left);
        Window.MouseDown(at, MouseButton.Left);
        Window.MouseUp(at, MouseButton.Left);
        Settle();
    }

    public void Press(Key key, RawInputModifiers keys = RawInputModifiers.None)
    {
        Window.KeyPress(key, keys, PhysicalKey.None, null);
        Window.KeyRelease(key, keys, PhysicalKey.None, null);
        Settle();
    }

    public void Type(string text)
    {
        Window.KeyTextInput(text);
        Settle();
    }

    public int[] Selected => [.. Grid.Selection.Rows.Indexes()];
}
