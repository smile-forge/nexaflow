using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Registry = Microsoft.Win32.Registry;
using RegistryValueKind = Microsoft.Win32.RegistryValueKind;

using Nexaflow.Features.Common;
using Nexaflow.Localization;
using Nexaflow.Features.WindowsRegistry.ViewModels;
using Nexaflow.Features.WindowsRegistry.Views;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;
using Nexaflow.Visuals.Avalonia.Common.Tables;
using Nexaflow.Visuals.Avalonia.Common.Trees;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The registry browser as the Avalonia shell draws it, on the shell's own application and themes, over a real key: the tree
/// and the page agree on the key selected, the grid shows the row the page selected, a right-click acts on the row under it,
/// the prompt's Enter is OK except in a multi-line value, and every control a journey names carries its AutomationId. The key
/// is a private, per-test <c>HKCU\Software\Nexaflow.Tests\{guid}</c>, deleted in cleanup.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("win-registry-ui")]
public class RegistryViewTests
{
    private string _sub = "";

    private string KeyPath => $@"HKCU\{_sub}";

    [TestInitialize]
    public void Setup()
    {
        _sub = $@"Software\Nexaflow.Tests\{Guid.NewGuid():N}";
        using var key = Registry.CurrentUser.CreateSubKey(_sub);
        key.SetValue("Alpha", "first");
        key.SetValue("Beta", 7, RegistryValueKind.DWord);
        key.SetValue("Lines", new[] { "one", "two" }, RegistryValueKind.MultiString);
        key.CreateSubKey("Child").Dispose();
    }

    [TestCleanup]
    public void Teardown()
    {
        try { Registry.CurrentUser.DeleteSubKeyTree(_sub, throwOnMissingSubKey: false); } catch { }
    }

    private RegistryViewModel AtTheKey()
    {
        var vm = new RegistryViewModel(Substitute.For<IShellServices>());
        vm.NavigateTo(KeyPath);
        return vm;
    }

    private static Window Show(Control view, ThemeOption theme = ThemeOption.Dark)
    {
        new ThemeManager(Application.Current!).Apply(theme);
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static Color Token(Window window, string key)
    {
        Assert.IsTrue(window.TryFindResource(key, window.ActualThemeVariant, out var found), $"the theme has no {key}");
        return ((ISolidColorBrush)found!).Color;
    }

    [TestMethod]
    public void TheView_DrawsTheRegistryViewModel()
    {
        var marks = typeof(RegistryView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType);
        CollectionAssert.Contains(marks.ToArray(), typeof(RegistryViewModel));
    }

    [TestMethod]
    public void TheView_CarriesTheIdsItsJourneyAndHelpPageName() => HeadlessShell.Run(() =>
    {
        var window = Show(new RegistryView(AtTheKey()));
        var ids = ((Control)window.Content!).GetSelfAndVisualDescendants().OfType<Control>()
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

        CollectionAssert.IsSubsetOf(
            new[] { "RegistryView", "Registry_RootSelector", "Registry_Export", "Registry_Import", "Registry_KeyTree", "Registry_ValueList" },
            ids.ToArray());
        window.Close();
    });

    [TestMethod]
    [CoversNode("registry-key-tree")]
    public void GoingToAKey_SelectsItsNode_AndListsItsValues() => HeadlessShell.Run(() =>
    {
        var vm = AtTheKey();
        var window = Show(new RegistryView(vm));
        var view = (Control)window.Content!;
        var tree = Named<NexaTree>(view, "Registry_KeyTree");

        Assert.IsNotNull(vm.SelectedNode);
        // A key's path in the registry's own casing, which is not always the one typed: a Windows image may name it SOFTWARE.
        Assert.AreEqual(KeyPath, vm.SelectedNode!.FullPath, ignoreCase: true);
        Assert.AreSame(vm.SelectedNode, tree.SelectedNode, "the tree marks the key the page is on");
        CollectionAssert.IsSubsetOf(new[] { "Alpha", "Beta", "Lines" }, vm.Values.Select(v => v.RawName).ToArray());

        // Picking another key in the tree goes there.
        var child = vm.SelectedNode.Children.Single(c => c.Name == "Child");
        tree.SelectedItem = tree.Rows!.RowOf(child);   // as a click on its row picks it
        Settle(window);
        Assert.AreEqual($@"{KeyPath}\Child", vm.CurrentKeyPath, ignoreCase: true);
        window.Close();
    });

    [TestMethod]
    [CoversNode("registry-key-tree")]
    public void TheSelectedKey_IsMarkedInTheThemesTokens() => HeadlessShell.Run(() =>
    {
        // Under a dark and a light theme, so the mark is the theme's tokens and not a colour fixed in the view.
        foreach (var theme in new[] { ThemeOption.Dark, ThemeOption.Light })
        {
            var vm = AtTheKey();
            var window = Show(new RegistryView(vm), theme);
            var tree = Named<NexaTree>((Control)window.Content!, "Registry_KeyTree");

            var row = tree.ItemOf(vm.SelectedNode)!;
            var frame = (Border)row.Header!;
            var outline = row.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Outline");

            Assert.AreEqual(Token(window, "Surface2Brush"), ((ISolidColorBrush)frame.Background!).Color, theme.ToString());
            Assert.AreEqual(Token(window, "AccentBrush"), ((ISolidColorBrush)outline.BorderBrush!).Color, theme.ToString());
            window.Close();
        }
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
    });

    [TestMethod]
    [CoversNode("registry-new-value")]
    public void TheNewValueMenu_ShowsEachTypeAsWritten() => HeadlessShell.Run(() =>
    {
        var window = Show(new RegistryView(AtTheKey()));
        var grid = Named<NexaGrid>((Control)window.Content!, "Registry_ValueList");
        var menu = grid.ContextMenu!;
        menu.Open(grid);
        Settle(window);
        var newValue = menu.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetAutomationId(m) == "Registry_NewValue");
        newValue.Open();
        Settle(window);
        var asString = newValue.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetAutomationId(m) == "Registry_NewValue_String");

        // Drawn as written: a header's first underscore would otherwise be taken for an access key, "(REG_SZ)" reading "(REGSZ)".
        var words = Str.Get("WindowsRegistry.ValueMenu.NewString");
        StringAssert.Contains(words, "_");
        Assert.IsTrue(asString.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == words), $"the item reads '{words}'");
        menu.Close();
        window.Close();
    });

    [TestMethod]
    [CoversNode("registry-value-list")]
    public void TheGridAndThePage_AgreeOnTheSelectedValue() => HeadlessShell.Run(() =>
    {
        var vm = AtTheKey();
        var window = Show(new RegistryView(vm));
        var grid = Named<NexaGrid>((Control)window.Content!, "Registry_ValueList");

        // As a search hit selects the value that matched: the row shows selected.
        vm.SelectedValue = vm.Values.Single(v => v.RawName == "Beta");
        Settle(window);
        Assert.AreSame(vm.SelectedValue, grid.SelectedItem);

        grid.SelectedItem = vm.Values.Single(v => v.RawName == "Alpha");
        Settle(window);
        Assert.AreEqual("Alpha", vm.SelectedValue?.RawName);
        window.Close();
    });

    [TestMethod]
    [CoversNode("registry-modify-value")]
    public void ARightClick_SelectsTheRowUnderIt() => HeadlessShell.Run(() =>
    {
        var vm = AtTheKey();
        var window = Show(new RegistryView(vm));
        var grid = Named<NexaGrid>((Control)window.Content!, "Registry_ValueList");
        var cell = grid.GetVisualDescendants().OfType<TextBlock>()
            .First(t => t.IsEffectivelyVisible && t.DataContext is RegistryValue { RawName: "Lines" });

        cell.RaiseEvent(new ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent, Source = cell });
        Settle(window);

        Assert.AreEqual("Lines", vm.SelectedValue?.RawName, "the menu acts on the row it was opened over");
        grid.ContextMenu?.Close();
        window.Close();
    });

    [TestMethod]
    [CoversNode("registry-input-prompt")]
    public void InAOneLinePrompt_EnterIsOk() => HeadlessShell.Run(() =>
    {
        var vm = AtTheKey();
        var window = Show(new RegistryView(vm));
        string? confirmed = null;

        vm.ShowInputPrompt("Title", "Label", "seed", v => confirmed = v, () => { });
        Settle(window);
        var box = Named<TextBox>((Control)window.Content!, "Registry_PromptValue");
        Assert.IsTrue(box.IsEffectivelyVisible, "the prompt opens over the page");
        Assert.IsFalse(box.AcceptsReturn);

        box.Focus();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle(window);

        Assert.AreEqual("seed", confirmed);
        Assert.IsFalse(vm.InputPrompt!.IsOpen);
        window.Close();
    });

    [TestMethod]
    [CoversNode("registry-modify-value")]
    public void ModifyingAMultiStringValue_EditsLines_AndEnterStartsANewOne() => HeadlessShell.Run(() =>
    {
        var vm = AtTheKey();
        var window = Show(new RegistryView(vm));

        vm.EditValueCommand.Execute(vm.Values.Single(v => v.RawName == "Lines"));
        Settle(window);
        var box = Named<TextBox>((Control)window.Content!, "Registry_PromptValue");
        Assert.IsTrue(box.AcceptsReturn, "a REG_MULTI_SZ is edited one string per line");
        Assert.AreEqual("one\ntwo", box.Text?.ReplaceLineEndings("\n"));

        box.Focus();
        box.CaretIndex = box.Text!.Length;
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Settle(window);

        Assert.IsTrue(vm.InputPrompt!.IsOpen, "Enter starts a line; OK is what finishes");
        Assert.AreEqual(3, vm.InputPrompt.Value.ReplaceLineEndings("\n").Split('\n').Length);
        vm.InputPrompt.CancelCommand.Execute(null);
        window.Close();
    });
}
