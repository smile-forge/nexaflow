using Nexaflow.IO.Common;
using System;
using System.IO;
using System.Linq;
using Nexaflow.Features.Common;
using Nexaflow.Features.Tabular.Templates;
using Nexaflow.Features.Tabular.ViewModels;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Tabular;

/// <summary>
/// The Tabular page's context preview: the file and its size in rows and columns, then a few of its first
/// columns as aligned text over the selected rows, or the rows where the grid stands — what the table holds,
/// not a second grid.
/// </summary>
[TestClass]
[TestCategory("Unit")]
[CoversNode("tabular-ai-preview")]
public class TabularContextPreviewTests
{
    [TestMethod]
    public void TheTable_IsAligned_OverItsFirstColumns_WithLongCellsCut()
    {
        var text = TabularPreviewTable.Format(
            ["id", "name", "city", "country", "zip"],
            [["1", "Ada", "London", "UK", "N1"], ["22", "A name far too long to fit", "Paris", "FR", "75"]]);

        var lines = text.Split('\n');
        Assert.AreEqual("id  name            city    country  …", lines[0], "the columns beyond the first four are marked, not shown");
        Assert.AreEqual("──  ──────────────  ──────  ───────", lines[1]);
        Assert.AreEqual("1   Ada             London  UK", lines[2]);
        Assert.AreEqual("22  A name far to…  Paris   FR", lines[3]);
        Assert.AreEqual(string.Empty, TabularPreviewTable.Format([], [["1"]]), "no columns, nothing to show");
    }
}
