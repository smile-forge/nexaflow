using Avalonia;

using NSubstitute;

using Nexaflow.Features.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Platform;
using Nexaflow.Shell.Themes;
using Nexaflow.Shell.ViewModels;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Shell.Options;

/// <summary>
/// Which tabs an Options save reopens. A refresh closes a tab and opens it again, which throws away whatever the page was doing, so
/// only the tabs whose settings changed are reopened — never a Network sweep in flight whose settings nobody touched.
/// </summary>
[TestClass]
[CoversNode("opt-save-validate")]
public class OptionsSaveRefreshTests
{
    public sealed class Touched : IFeatureConfig
    {
        public string ConfigName => "test-touched";
        public string FriendlyName => "Touched";
        public string Value { get; set; } = "";
    }

    public sealed class Untouched : IFeatureConfig
    {
        public string ConfigName => "test-untouched";
        public string FriendlyName => "Untouched";
        public string Value { get; set; } = "";
    }

    /// <summary>Each config its own page's model, as when no session is given.</summary>
    private static ConfigPageModels RowsOnly()
        => new(_ => null, session: null, new ShellAppearance(new ThemeManager(Application.Current!), new BatteryAnimationGuard(Substitute.For<IPowerSource>())));

    private static ConfigEditViewModel Section(IFeatureConfig config)
        => new(config, config.ConfigName, config.FriendlyName, Substitute.For<IConfigRulings>(), RowsOnly());

    [TestMethod]
    public void A_save_reopens_only_the_tabs_whose_settings_changed() => HeadlessShell.Run(() =>
    {
        var touched   = Section(new Touched());
        var untouched = Section(new Untouched());

        touched.Properties.Single(p => p.PropertyName == nameof(Touched.Value)).Value = "changed";

        CollectionAssert.AreEqual(new[] { typeof(Touched) }, OptionsViewModel.ConfigTypesToRefresh([touched, untouched]).ToArray());
    });

    [TestMethod]
    public void A_save_that_changed_nothing_reopens_nothing() => HeadlessShell.Run(()
        => Assert.AreEqual(0, OptionsViewModel.ConfigTypesToRefresh([Section(new Untouched())]).Count));
}
