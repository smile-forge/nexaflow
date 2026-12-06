using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Themes;

/// <summary>
/// The date picker the shell does not restyle: Fluent's, which each theme gives its accent. What is pinned is that its calendar is
/// built whole — six weeks of day cells — and that the chosen day is marked in the accent of the theme shown, in a plain theme and an
/// immersive one alike.
/// </summary>
[TestClass]
[CoversNode("theme-datepicker")]
public class DatePickerThemeTests
{
    private static readonly DateTime Chosen = new(2026, 10, 25);

    private static (Window Window, Calendar Calendar) Shown()
    {
        var calendar = new Calendar { DisplayDate = Chosen, SelectedDate = Chosen };
        var window   = new Window { Width = 400, Height = 400, Content = calendar };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return (window, calendar);
    }

    [TestMethod]
    public void TheMonthIsSixWeeksOfDayCells() => HeadlessShell.Run(() =>
    {
        var (window, calendar) = Shown();
        try
        {
            Assert.AreEqual(42, calendar.GetVisualDescendants().OfType<CalendarDayButton>().Count(), "the month grid is six weeks of seven days");
        }
        finally { window.Close(); }
    });

    [TestMethod]
    [DataRow(ThemeOption.Dark)]
    [DataRow(ThemeOption.Ocean)]
    public void TheChosenDayIsMarkedInTheThemesAccent(ThemeOption theme) => HeadlessShell.Run(() =>
    {
        var app    = Application.Current!;
        var themes = new ThemeManager(app);
        themes.Apply(theme);
        var (window, calendar) = Shown();
        try
        {
            Assert.IsTrue(app.TryGetResource("AccentColor", NexaThemes.VariantOf(theme), out var accent) && accent is Color);

            var chosen = calendar.GetVisualDescendants().OfType<CalendarDayButton>().Single(d => d.DataContext is DateTime date && date == Chosen);
            var inks   = chosen.GetSelfAndVisualDescendants().OfType<Border>().SelectMany(b => new[] { b.Background, b.BorderBrush })
                               .Concat([chosen.Background, chosen.BorderBrush])
                               .OfType<ISolidColorBrush>().Select(b => b.Color);

            CollectionAssert.Contains(inks.ToList(), (Color)accent!, $"{theme}: the chosen day is not marked in the theme's accent");
        }
        finally
        {
            window.Close();
            themes.Apply(ThemeOption.Dark);
        }
    });
}
