using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Shell.Controls;
using Nexaflow.Features.Common.ThisPc;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// The rows a picker is handed: one <see cref="ThisPcItemSet.Collect"/> feeds the pickers and the file browser alike, so they
/// can't disagree on what This PC contains. A picker's result goes straight to ordinary <c>System.IO</c> callers, so the merge
/// hands it only places with a real path of their own, each once.
/// </summary>
[TestClass]
[CoversNode("win-cux-folder-picker")]
public class PickerProvidedRootsTests
{
    /// <summary>Describes each of its rows as given: available unless named in <paramref name="gone"/>, with a fuller
    /// label where <paramref name="labels"/> has one.</summary>
    private sealed class TestProvider(string id, IReadOnlyList<ThisPcItem> items, IReadOnlyCollection<string>? gone = null,
                                      IReadOnlyDictionary<string, string>? labels = null) : IThisPcItemProvider
    {
        public string ProviderId => id;
        public event System.Action? Changed { add { } remove { } }
        public IReadOnlyList<ThisPcItem> GetItems() => items;

        public Task<ThisPcItemDetail> GetDetailAsync(ThisPcItem item, CancellationToken ct = default)
            => Task.FromResult(new ThisPcItemDetail
            {
                Available = gone?.Contains(item.Id) != true,
                Label     = labels?.GetValueOrDefault(item.Id),
            });
    }

    private static ThisPcItem Volume(string path, string label, ThisPcItemIcon icon = ThisPcItemIcon.Disk) =>
        new() { Id = "drive." + path[0], Label = label, TargetPath = path, TypeLabel = "Local Disk", Icon = icon,
                Backing = ThisPcItemBacking.OwnPath };

    private static ThisPcItem Provided(string id, string path) =>
        new() { Id = id, Label = "Cloud " + id, TargetPath = path, TypeLabel = "Cloud", Icon = ThisPcItemIcon.Cloud };

    // ── What the shared merge hands a picker ─────────────────────────────────

    [TestMethod]
    public void TheMergeSkipsALocationThatIsAlreadyAVolume()
    {
        var volumes  = new TestProvider("drive", [Volume(@"C:\", "System (C:)")]);
        var provided = new TestProvider("test", [Provided("dup", @"C:\")]);

        var rows = ThisPcItemSet.Collect([provided, volumes], allowVirtual: false);

        CollectionAssert.AreEqual(new[] { "drive.C" }, rows.Select(r => r.Item.Id).ToArray());
    }

    [TestMethod]
    public void TheMergeSkipsALocationAPickerCouldNotHandBackAPathFor()
    {
        var provider = new TestProvider("test",
            [new ThisPcItem { Id = "cloudonly", Label = "Cloud", TargetPath = "cloud://acct", TypeLabel = "Cloud",
                              Backing = ThisPcItemBacking.Virtual }]);

        Assert.AreEqual(0, ThisPcItemSet.Collect([provider], allowVirtual: false).Count);
    }
}
