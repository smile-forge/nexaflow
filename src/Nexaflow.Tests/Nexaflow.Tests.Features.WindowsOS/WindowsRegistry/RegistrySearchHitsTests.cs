using Nexaflow.Features.WindowsRegistry.Model;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsRegistry;

/// <summary>The step-through set behind the search chip: where it starts, how it wraps, and what it remembers matched.</summary>
[TestClass]
[CoversNode("win-registry-search")]
public class RegistrySearchHitsTests
{
    private static RegistryKeyPath Key(string fullPath)
    {
        Assert.IsTrue(RegistryKeyPath.TryParse(fullPath, out var key), fullPath);
        return key;
    }

    private static RegistrySearchHits Three()
    {
        var hits = new RegistrySearchHits();
        hits.Replace([(Key(@"HKCU\A"), "Value"), (Key(@"HKCU\B"), null), (Key(@"HKCU\C"), "Other")]);
        return hits;
    }

    [TestMethod]
    public void ASearch_StartsOnItsFirstHit()
    {
        var hits = Three();
        Assert.AreEqual(3, hits.Count);
        Assert.AreEqual(0, hits.Position);
        Assert.AreEqual(Key(@"HKCU\A"), hits.Current);
    }

    [TestMethod]
    public void Stepping_WrapsAtEitherEnd()
    {
        var hits = Three();
        Assert.AreEqual(Key(@"HKCU\C"), hits.Step(-1), "back from the first is the last");
        Assert.AreEqual(Key(@"HKCU\A"), hits.Step(+1), "on from the last is the first");
        Assert.AreEqual(Key(@"HKCU\B"), hits.Step(+1));
    }

    [TestMethod]
    public void EachHit_RemembersTheValueThatMatched_AcrossANarrowing()
    {
        var hits = Three();
        Assert.AreEqual("Value", hits.ValueFor(Key(@"hkcu\a")), "found the registry's way, case-insensitively");
        Assert.IsNull(hits.ValueFor(Key(@"HKCU\B")), "the key's own name matched");

        hits.Narrow([Key(@"HKCU\C")]);
        Assert.AreEqual(1, hits.Count);
        Assert.AreEqual(Key(@"HKCU\C"), hits.Current);
        Assert.AreEqual("Other", hits.ValueFor(Key(@"HKCU\C")));
    }

    [TestMethod]
    public void NoHits_HaveNothingToStepTo()
    {
        var hits = new RegistrySearchHits();
        hits.Replace([]);
        Assert.AreEqual(-1, hits.Position);
        Assert.IsNull(hits.Current);
        Assert.IsNull(hits.Step(+1));

        var cleared = Three();
        cleared.Clear();
        Assert.AreEqual(0, cleared.Count);
        Assert.IsNull(cleared.ValueFor(Key(@"HKCU\A")));
    }
}
