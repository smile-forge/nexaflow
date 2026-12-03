using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>
/// The shared chrome of a tab-modal form. What a host leans on is small and easy to break without noticing: a closed card is
/// not visible — it takes no layout and blocks nothing behind it — an open one shows with focus inside it, and Escape runs the
/// form's own cancel command, whichever one it currently has.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class ModalCardTests
{
    private sealed class Counter : ICommand
    {
        public int Runs;
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => Runs++;
    }

    /// <summary>A card over a page, its form one button, in a window with Generic.axaml's theme for it.</summary>
    private static void WithCard(Action<ModalCard, Button, Window> test, ICommand? cancel = null) => AvaloniaSession.Run(() =>
    {
        var ok = new Button { Content = "OK" };
        var card = new ModalCard { Header = "Take snapshot", Content = ok, CancelCommand = cancel };
        var page = new Grid();
        page.Children.Add(new Button { Content = "Behind" });
        page.Children.Add(card);
        Themed.Showing(page, window => test(card, ok, window));
    });

    private static void Open(ModalCard card, Window window)
    {
        card.IsOpen = true;
        Themed.Settle(window);
    }

    [TestMethod]
    public void AClosedCard_IsNotVisible_AndOpeningItShowsIt() => WithCard((card, _, window) =>
    {
        Assert.IsFalse(card.IsVisible, "closed by default: no layout, nothing blocked");

        Open(card, window);
        Assert.IsTrue(card.IsVisible);
        Assert.IsTrue(card.GetVisualDescendants().OfType<Control>().Any(c => c.Name == "PART_Card"), "its card is templated");

        card.IsOpen = false;
        Themed.Settle(window);
        Assert.IsFalse(card.IsVisible);
    });

    [TestMethod]
    public void Opening_MovesFocusIntoTheCard() => WithCard((card, ok, window) =>
    {
        Open(card, window);
        Assert.IsTrue(ok.IsFocused, "the form's first stop has focus, so Escape and the keyboard reach the card");
    });

    [TestMethod]
    public void Escape_RunsTheFormsCancelCommand() => WithCard((card, _, window) =>
    {
        Open(card, window);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        Assert.AreEqual(1, ((Counter)card.CancelCommand!).Runs);
    }, new Counter());

    [TestMethod]
    public void ReplacingTheCancelCommand_RebindsEscape() => WithCard((card, _, window) =>
    {
        var first = (Counter)card.CancelCommand!;
        var second = new Counter();
        card.CancelCommand = second;

        Open(card, window);
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);

        Assert.AreEqual(0, first.Runs, "a replaced command must not keep answering Escape");
        Assert.AreEqual(1, second.Runs);
    }, new Counter());

    [TestMethod]
    public void TheTone_ColoursTheCardsBorder() => WithCard((card, _, window) =>
    {
        card.Tone = ModalTone.Danger;
        Open(card, window);
        Assert.IsTrue(card.Classes.Contains(":danger"), "danger is what the theme styles by");

        card.Tone = ModalTone.Accent;
        Assert.IsFalse(card.Classes.Contains(":danger"));
        Assert.IsTrue(card.Classes.Contains(":accent"));
    });
}
