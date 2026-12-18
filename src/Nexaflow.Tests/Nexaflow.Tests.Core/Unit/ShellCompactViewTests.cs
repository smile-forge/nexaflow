using Nexaflow.Shell;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// The shell's Compact view starts where the visuals start — compact, the rows as they were drawn — and out of it a row is a
/// tenth taller, in whole pixels.
/// </summary>
[TestClass]
[DoNotParallelize]   // sets RowDensity, which is process-wide
[CoversNode("opt-shell-compact-view")]
public class ShellCompactViewTests
{
    [TestMethod]
    public void TheSettingsDefault_IsTheDensityTheVisualsStartAt()
    {
        Assert.IsTrue(new ShellConfig().CompactView);
        Assert.IsTrue(RowDensity.IsCompact);
    }

    [TestMethod]
    public void OutOfCompactView_ARowIsATenthTaller_InWholePixels()
    {
        try
        {
            Assert.AreEqual(23d, RowDensity.RowHeight(23));
            RowDensity.IsCompact = false;
            Assert.AreEqual(25d, RowDensity.RowHeight(23));
        }
        finally { RowDensity.IsCompact = true; }
    }
}
