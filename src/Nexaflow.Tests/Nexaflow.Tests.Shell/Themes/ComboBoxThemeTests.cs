using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Themes;

/// <summary>
/// The shell's combo box, as every view gets it by naming none: the closed box shows what the open list shows — the item's display
/// member, or its template where it has one — never the item's <c>ToString()</c>; and an editable combo types into the theme's own
/// text box, with the chosen item's presenter put away.
/// </summary>
[TestClass]
[CoversNode("opt-editor-listsource")]
[CoversNode("theme-combobox")]
public class ComboBoxThemeTests
{
    public sealed record Choice(string Value, string Label);

    private static readonly Choice[] Choices = [new("a", "Alpha"), new("b", "Beta")];

    /// <summary><paramref name="combo"/> shown and laid out in a window of its own, which the caller closes.</summary>
    private static Window Shown(ComboBox combo)
    {
        var window = new Window { Width = 300, Height = 80, Content = combo };
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    /// <summary>Every text the closed combo draws, with its second item chosen.</summary>
    private static List<string> ClosedText(Action<ComboBox> configure)
    {
        var combo = new ComboBox { ItemsSource = Choices };
        configure(combo);
        combo.SelectedIndex = 1;

        var window = Shown(combo);
        try
        {
            return [.. combo.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "")];
        }
        finally { window.Close(); }
    }

    [TestMethod]
    public void TheClosedBoxShowsTheDisplayMember() => HeadlessShell.Run(() =>
    {
        var shown = ClosedText(combo => combo.DisplayMemberBinding = new Binding(nameof(Choice.Label)));

        CollectionAssert.Contains(shown, "Beta");
        Assert.IsFalse(shown.Any(t => t.Contains(nameof(Choice))), $"the item's ToString() showed: {string.Join(" | ", shown)}");
    });

    [TestMethod]
    public void AnItemTemplateIsWhatTheClosedBoxShows() => HeadlessShell.Run(() =>
    {
        var shown = ClosedText(combo => combo.ItemTemplate = new FuncDataTemplate<Choice>((choice, _) => new TextBlock { Text = choice.Value }));

        CollectionAssert.Contains(shown, "b");
        CollectionAssert.DoesNotContain(shown, "Beta");
    });

    [TestMethod]
    public void AnEditableComboTypesIntoItsOwnTextBox() => HeadlessShell.Run(() =>
    {
        var combo  = new ComboBox { IsEditable = true, ItemsSource = new[] { "Alpha", "Beta" }, Text = "Gamma" };
        var window = Shown(combo);
        try
        {
            var editor = combo.GetVisualDescendants().OfType<TextBox>().SingleOrDefault(t => t.Name == "PART_EditableTextBox");
            var chosen = combo.GetVisualDescendants().OfType<ContentControl>().Single(c => c.Name == "ContentPresenter");

            Assert.IsNotNull(editor, "an editable combo has no PART_EditableTextBox to type into");
            Assert.IsTrue(editor.IsVisible);
            Assert.AreEqual("Gamma", editor.Text);
            Assert.IsFalse(chosen.IsVisible, "the chosen item's presenter is put away while the combo is typed into");
        }
        finally { window.Close(); }
    });
}
