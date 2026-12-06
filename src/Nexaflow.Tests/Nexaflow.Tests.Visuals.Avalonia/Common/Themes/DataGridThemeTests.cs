using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Themes;

/// <summary>
/// The DataGrid as Generic.axaml draws it. A page's grid takes everything it looks like from these themes, so what is pinned
/// is what a page would otherwise have to set itself: every part the grid looks up by name is there (rows are made at all),
/// the header band and its words are the deep and muted tokens, and a row's wash is the surface token under the pointer and
/// the deeper one while selected — resolved from the window's resources, so a theme switch retints them.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class DataGridThemeTests
{
    private sealed record Row(string Name);

    // A distinct colour per token, so an assertion names the one token a part resolved.
    private static readonly ISolidColorBrush Deep     = new SolidColorBrush(Color.FromRgb(0x10, 0x10, 0x10));
    private static readonly ISolidColorBrush Surface  = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20));
    private static readonly ISolidColorBrush Surface2 = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30));
    private static readonly ISolidColorBrush Border   = new SolidColorBrush(Color.FromRgb(0x40, 0x40, 0x40));
    private static readonly ISolidColorBrush Muted    = new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50));
    private static readonly ISolidColorBrush Text     = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60));

    /// <summary>A three-row grid in a themed window that carries the tokens.</summary>
    private static void WithGrid(Action<DataGrid, Window> test) => AvaloniaSession.Run(() =>
    {
        var grid = new DataGrid
        {
            ItemsSource = new[] { new Row("alpha"), new Row("beta"), new Row("gamma") },
            AutoGenerateColumns = false,
        };
        grid.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Binding(nameof(Row.Name)), Width = new DataGridLength(1, DataGridLengthUnitType.Star) });

        var window = Themed.Window(grid, 400, 300);
        window.Resources["DeepBgBrush"]    = Deep;
        window.Resources["SurfaceBrush"]   = Surface;
        window.Resources["Surface2Brush"]  = Surface2;
        window.Resources["BorderBrush"]    = Border;
        window.Resources["TextMutedBrush"] = Muted;
        window.Resources["TextBrush"]      = Text;
        window.Show();
        Themed.Settle(window);
        try
        {
            test(grid, window);
        }
        finally
        {
            window.Close();
        }
    });

    private static DataGridRow[] Rows(DataGrid grid) =>
        grid.GetVisualDescendants().OfType<DataGridRow>().OrderBy(r => r.Index).ToArray();

    private static IBrush? Wash(DataGridRow row) =>
        row.GetVisualDescendants().OfType<Rectangle>().Single(r => r.Name == "BackgroundRectangle").Fill;

    [TestMethod]
    public void EveryPartTheGridLooksUp_IsThere_SoItsRowsAreMade() => WithGrid((grid, _) =>
    {
        Assert.AreEqual(3, Rows(grid).Length, "a template missing a part the grid finds by name makes no rows");
        Assert.IsTrue(grid.GetVisualDescendants().OfType<DataGridCell>().Any(), "and each row its cells");
    });

    [TestMethod]
    public void TheHeaderBand_IsTheDeepToken_ItsWordsTheMutedOne() => WithGrid((grid, _) =>
    {
        var header = grid.GetVisualDescendants().OfType<DataGridColumnHeader>().Single(h => Equals(h.Content, "Name"));

        Assert.AreSame(Deep, header.Background);
        Assert.AreSame(Muted, header.Foreground);
    });

    [TestMethod]
    public void ARow_KeepsItsSurface_UntilPointedAtOrSelected() => WithGrid((grid, window) =>
    {
        var rows = Rows(grid);
        Assert.AreNotSame(Surface, Wash(rows[0]));
        Assert.AreNotSame(Surface2, Wash(rows[0]));

        grid.SelectedIndex = 1;
        Themed.Settle(window);
        Assert.AreSame(Surface2, Wash(rows[1]), "selected: the deeper wash");

        var centre = rows[2].TranslatePoint(new Point(rows[2].Bounds.Width / 2, rows[2].Bounds.Height / 2), window)!.Value;
        window.MouseMove(centre, RawInputModifiers.None);
        Themed.Settle(window);
        Assert.AreSame(Surface, Wash(rows[2]), "under the pointer: the surface wash");
    });
}
