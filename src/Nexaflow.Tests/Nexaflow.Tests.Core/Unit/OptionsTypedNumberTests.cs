using Nexaflow.Shell.ViewModels;
using Nexaflow.Features.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>A number typed into a setting's box is the number Options saves.</summary>
[TestClass]
[CoversNode("opt-save-validate")]
public class OptionsTypedNumberTests
{
    public sealed class Sounding : IFeatureConfig
    {
        public string ConfigName => "test-sounding";
        public string FriendlyName => "Sounding";
        public double Volume { get; set; } = 0.8;
        public int Bars { get; set; } = 64;
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void ANumberTypedIntoASettingsBox_IsTheNumberSaved()
    {
        var real    = new Sounding();
        var section = new ConfigEditViewModel(real, "test-sounding", "Sounding", TestRuntimes.Config, TestRuntimes.RowsOnly);

        // What a box hands over when it is left: the words typed in it.
        section.Properties.Single(p => p.PropertyName == nameof(Sounding.Volume)).Value = "0.3";
        section.Properties.Single(p => p.PropertyName == nameof(Sounding.Bars)).Value   = "32";
        section.ApplyToReal();

        Assert.AreEqual(0.3, real.Volume, 1e-9, "a fraction typed is the fraction saved");
        Assert.AreEqual(32, real.Bars, "a whole number typed is the number saved");
    }
}
