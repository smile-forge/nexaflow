using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.OneDrive;
using Nexaflow.Features.OneDrive.Services;
using Nexaflow.Features.OneDrive.ViewModels;
using Nexaflow.Features.OneDrive.Views;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// Options → OneDrive as the Avalonia shell draws it, on the shell's own application and themes: the empty state while nothing
/// is found or added; a card per location, the ✕ only on an added one and the Detected tag only on a found one; a location left
/// off This PC fading; and an edit in the page reaching the Options panel as a change, and the config only on Save.
/// <para>
/// No registry is read: the account is found through the environment variable OneDrive sets, handed to the detector.
/// </para>
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("onedrive-options")]
public class OneDriveOptionsViewTests
{
    private static OneDriveOptionsViewModel Model(OneDriveConfig config, string? syncFolder = null) =>
        new(config, new OneDriveDetector(new NoRegistry(), name => name == "OneDriveConsumer" ? syncFolder : null));

    private static (OneDriveOptionsView View, Window Window) Show(OneDriveOptionsViewModel model)
    {
        var themes = new ThemeManager(Application.Current!);
        themes.Apply(ThemeOption.Dark);
        var view = new OneDriveOptionsView(model);
        var window = new Window { Width = 640, Height = 420, Content = view };
        window.Show();
        Settle(window);
        return (view, window);
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    private static IEnumerable<Control> Shown(Control root, string automationId) =>
        root.GetVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible && AutomationProperties.GetAutomationId(c) == automationId);

    [TestMethod]
    public void TheView_DrawsTheOneDriveConfig() =>
        CollectionAssert.Contains(typeof(OneDriveOptionsView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(),
                                  typeof(OneDriveConfig));

    [TestMethod]
    public void WithNothingFoundOrAdded_ThePageSaysSo_AndOffersAFolder() => HeadlessShell.Run(() =>
    {
        var (view, window) = Show(Model(new OneDriveConfig()));

        Assert.IsTrue(view.GetVisualDescendants().OfType<Border>().Any(b => b.Classes.Contains("card") && b.IsEffectivelyVisible),
                      "the empty state shows instead of an empty list");
        Assert.AreEqual(1, Shown(view, "OneDriveOpt_AddFolder").Count());
        Assert.AreEqual(0, Shown(view, "OneDriveOpt_RemoveFolder").Count());
        window.Close();
    });

    [TestMethod]
    public void OnlyAnAddedFolderCanBeRemoved_AndALocationLeftOffThisPcFades() => HeadlessShell.Run(() =>
    {
        var sync   = TestTemp.CreateSubdirectory("onedrive-view");
        var config = new OneDriveConfig { Custom = [new SyncFolderEntry("onedrive.custom.a", "Archive", sync.FullName)] };
        var model  = Model(config, sync.FullName);
        var (view, window) = Show(model);

        Assert.AreEqual(2, model.Rows.Count);
        Assert.AreEqual(1, Shown(view, "OneDriveOpt_RemoveFolder").Count(), "the ✕ is on the added folder alone");
        Assert.AreEqual(2, Shown(view, "OneDriveOpt_Shown").Count());

        model.Rows[0].Shown = false;
        Settle(window);
        var cards = view.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("card") && b.IsEffectivelyVisible).ToList();
        Assert.AreEqual(1, cards.Count(c => c.Classes.Contains("hidden")), "the unticked location reads as left off");
        window.Close();
    });

    [TestMethod]
    public void AnEditInThePage_IsAChangeToTheOptionsPanel_AndReachesTheConfigOnlyOnSave() => HeadlessShell.Run(() =>
    {
        var sync   = TestTemp.CreateSubdirectory("onedrive-view");
        var config = new OneDriveConfig();
        var (view, window) = Show(Model(config, sync.FullName));
        var told = 0;
        view.HasChangesChanged += (_, _) => told++;

        var box = view.GetVisualDescendants().OfType<TextBox>().Single();
        Assert.AreEqual("OneDrive", box.Text);
        box.Text = "Home";
        Settle(window);

        Assert.IsTrue(view.HasChanges);
        Assert.AreEqual(1, told);
        Assert.AreEqual(0, config.Overrides.Count);

        view.Apply();
        Assert.AreEqual("Home", config.Overrides.Single().Label);
        Assert.IsFalse(view.HasChanges);
        window.Close();
    });

    [TestMethod]
    public void TheView_HardCodesNoColour()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !Directory.Exists(System.IO.Path.Combine(root.FullName, "src", "Nexaflow.Features"))) root = root.Parent;
        Assert.IsNotNull(root, "the repository root is above the test output");

        var xaml = File.ReadAllText(System.IO.Path.Combine(root.FullName, "src", "Nexaflow.Features", "Nexaflow.Features.OneDrive", "Views", "OneDriveOptionsView.axaml"));
        Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(xaml, @"=""#[0-9A-Fa-f]{6,8}"""),
            "the OneDrive page must not hard-code a colour — see docs/theming.md");
    }

    private sealed class NoRegistry : IRegistryView
    {
        public IReadOnlyList<string> SubKeyNames(string path) => [];
        public string? GetString(string path, string valueName) => null;
    }
}
