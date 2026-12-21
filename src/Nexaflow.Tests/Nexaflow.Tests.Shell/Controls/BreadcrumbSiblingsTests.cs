using System.Collections.ObjectModel;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Localization;
using Nexaflow.Shell.Controls;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Controls;

/// <summary>
/// The ▾ after a crumb whose page says what is beside it: nothing is read until it is opened, it is read again each time, the crumb's own
/// place is chosen in the list, and the one picked is gone to — while the crumb itself goes where it always did.
/// </summary>
[TestClass]
[CoversNode("chrome-breadcrumb-dropdown")]
public class BreadcrumbSiblingsTests
{
    private readonly List<string> _went = [];
    private int _reads;

    private BreadcrumbSegment Place(string name) => new() { Label = name, Path = @"C:\" + name, Navigate = () => _went.Add(name) };

    /// <summary>A crumb for "docs", beside whatever <paramref name="read"/> says.</summary>
    private BreadcrumbSegment Docs(Func<CancellationToken, Task<IReadOnlyList<BreadcrumbSegment>>> read)
    {
        var crumb = Place("docs");
        crumb.SiblingsReader = ct => { _reads++; return read(ct); };
        return crumb;
    }

    private static (Window Window, List<Button> Buttons) Show(params BreadcrumbSegment[] segments)
    {
        var bar    = new BreadcrumbBar { Segments = new ObservableCollection<BreadcrumbSegment>(segments) };
        var window = new Window { Width = 800, Height = 500, Content = bar };
        window.Show();
        Settle(window);
        return (window, [.. bar.FindControl<StackPanel>("CrumbPanel")!.Children.OfType<Button>()]);
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static Control? Dropped(Button chevron) => ((Border)((Flyout)chevron.Flyout!).Content!).Child;

    [TestMethod]
    public void NothingIsReadUntilItIsOpened_AndEachOpeningReadsAgain() => HeadlessShell.Run(() =>
    {
        var (window, buttons) = Show(Place("top"), Docs(_ => Task.FromResult<IReadOnlyList<BreadcrumbSegment>>([Place("docs"), Place("music")])));

        Assert.AreEqual(3, buttons.Count, "a crumb whose page says nothing of what is beside it has no ▾");
        Assert.AreEqual(0, _reads);

        buttons[2].Flyout!.ShowAt(buttons[2]);
        Settle(window);
        buttons[2].Flyout!.Hide();
        buttons[2].Flyout!.ShowAt(buttons[2]);
        Settle(window);

        Assert.AreEqual(2, _reads);
        window.Close();
    });

    [TestMethod]
    public void ItsOwnPlaceIsChosen_AndThePlacePickedIsGoneTo() => HeadlessShell.Run(() =>
    {
        var (window, buttons) = Show(Docs(_ => Task.FromResult<IReadOnlyList<BreadcrumbSegment>>([Place("desk"), Place("docs"), Place("music")])));
        buttons[1].Flyout!.ShowAt(buttons[1]);
        Settle(window);

        var list = (ListBox)Dropped(buttons[1])!;
        CollectionAssert.AreEqual(new[] { "desk", "docs", "music" }, list.Items.Cast<string>().ToArray());
        Assert.AreEqual(1, list.SelectedIndex, "where the reader is");

        list.SelectedIndex = 2;
        Assert.AreEqual(0, _went.Count, "moving along the list goes nowhere yet");
        list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });

        CollectionAssert.AreEqual(new[] { "music" }, _went);
        Assert.IsFalse(buttons[1].Flyout!.IsOpen, "picked, the list closes");
        window.Close();
    });

    [TestMethod]
    public void TheCrumbItself_StillGoesWhereItSays() => HeadlessShell.Run(() =>
    {
        var (window, buttons) = Show(Docs(_ => Task.FromResult<IReadOnlyList<BreadcrumbSegment>>([])));

        buttons[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));

        CollectionAssert.AreEqual(new[] { "docs" }, _went);
        Assert.AreEqual(0, _reads);
        window.Close();
    });

    [TestMethod]
    public void WhatCannotBeRead_IsSaid_AndClosingLetsGoOfTheRead() => HeadlessShell.Run(() =>
    {
        var reading = new TaskCompletionSource<IReadOnlyList<BreadcrumbSegment>>();
        CancellationToken asked = default;
        var (window, buttons) = Show(Docs(ct => { asked = ct; return reading.Task; }));

        buttons[1].Flyout!.ShowAt(buttons[1]);
        Settle(window);
        Assert.AreEqual(Str.Get("Shell.Breadcrumb.ReadingSiblings"), ((TextBlock)Dropped(buttons[1])!).Text);

        reading.SetException(new IOException("gone"));
        Settle(window);
        Assert.AreEqual(Str.Get("Shell.Breadcrumb.NoSiblings"), ((TextBlock)Dropped(buttons[1])!).Text);

        buttons[1].Flyout!.Hide();
        Assert.IsTrue(asked.IsCancellationRequested);
        window.Close();
    });
}
