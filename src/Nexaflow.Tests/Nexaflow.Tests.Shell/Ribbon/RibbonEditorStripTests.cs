using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Icons;
using Nexaflow.Session;
using Nexaflow.Session.Models;
using Nexaflow.Shell.Controls.Ribbon;
using Nexaflow.Shell.Models;
using Nexaflow.Shell.Themes;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Ribbon;

/// <summary>
/// The editor's strip as it is drawn: each card is the list item UI Automation selects, known by the card's id, and a card moved with
/// the arrows stays selected — the list sees a move as the card removed and added back, which on its own drops the selection and closes
/// the panel the arrows are on.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("ribbon-editor-draft")]
public class RibbonEditorStripTests
{
    private static RibbonEditorViewModel Editor() => new(
        [
            new RibbonItem { Label = "Projects", Icon = IconRef.Emoji("🗂"), PageKind = "Projects" },
            new RibbonItem { Kind = RibbonItemKind.Separator },
            new RibbonItem { Label = "Chat", Icon = IconRef.Emoji("💬"), PageKind = "AIChat" },
        ],
        [],
        loadDefaults: () => [],
        commit: _ => { },
        close: () => { },
        findResource: key => key switch
        {
            "TextMutedBrush" or "TextBrush" => Brushes.White,
            "Ribbon.ButtonBg" or "BgBrush"  => Brushes.Black,
            _                               => null,
        });

    /// <summary>The editor shown on the shell's application and theme, and its strip.</summary>
    private static (Window Window, ListBox Strip) Show(RibbonEditorViewModel editor)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var view   = new RibbonEditor { DataContext = editor };
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        Settle(window);
        var strip = view.GetVisualDescendants().OfType<ListBox>()
                        .Single(list => AutomationProperties.GetAutomationId(list) == "RibbonEditor_Strip");
        return (window, strip);
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    [TestMethod]
    public void EachCardIsTheListItemKnownByItsId() => HeadlessShell.Run(() =>
    {
        var editor          = Editor();
        var (window, strip) = Show(editor);
        try
        {
            foreach (var card in editor.Cards)
            {
                var item = strip.ContainerFromItem(card);
                Assert.IsInstanceOfType<ListBoxItem>(item);
                Assert.AreEqual(card.AutomationId, AutomationProperties.GetAutomationId(item!), "the id is on the item UI Automation selects");
            }
        }
        finally { window.Close(); }
    });

    [TestMethod]
    public void ACardMovedWithTheArrowsStaysSelected() => HeadlessShell.Run(() =>
    {
        var editor          = Editor();
        var (window, strip) = Show(editor);
        try
        {
            var chat = editor.Cards.Single(card => card.Item.Label == "Chat");
            editor.Selected = chat;
            Settle(window);

            editor.MoveLeftCommand.Execute(null);
            Settle(window);
            Assert.AreSame(chat, editor.Selected, "the moved card is still the one being edited");
            Assert.AreSame(chat, strip.SelectedItem, "and still the strip's selection");
            Assert.AreEqual(1, editor.Cards.IndexOf(chat));

            // A second press moves it again: the arrows are still there to press.
            editor.MoveLeftCommand.Execute(null);
            Settle(window);
            Assert.AreEqual(0, editor.Cards.IndexOf(chat));
            Assert.AreSame(chat, strip.SelectedItem);
        }
        finally { window.Close(); }
    });
}
