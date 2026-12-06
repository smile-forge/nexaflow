using Nexaflow.Features.WindowsRegistry.Model;
using Nexaflow.Features.WindowsRegistry.Services;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsRegistry;

/// <summary>
/// How the feature names a key: split from and joined into the <c>HKCU\Software\Foo</c> form, walked up and down, and
/// compared the registry's way. Pure — no key is opened.
/// </summary>
[TestClass]
[CoversNode("registry-key-tree")]
public class RegistryKeyPathTests
{
    private static RegistryKeyPath Key(string fullPath)
    {
        Assert.IsTrue(RegistryKeyPath.TryParse(fullPath, out var key), fullPath);
        return key;
    }

    [TestMethod]
    public void TryParse_ReadsTheTokenOrTheHivesFullName_AndTrimsSeparators()
    {
        var key = Key(@"HKCU\Software\Foo\");
        Assert.AreSame(RegistryRoot.CurrentUser, key.Root);
        Assert.AreEqual(@"Software\Foo", key.SubPath);

        Assert.AreEqual(key, Key(@"HKEY_CURRENT_USER\Software\Foo"));
        Assert.IsTrue(Key("hklm").IsHive);
    }

    [TestMethod]
    public void TryParse_RefusesWhatNamesNoOfferedHive()
    {
        Assert.IsFalse(RegistryKeyPath.TryParse(@"HKU\S-1-5-18", out _));
        Assert.IsFalse(RegistryKeyPath.TryParse("", out _));
        Assert.IsFalse(RegistryKeyPath.TryParse(null, out _));
    }

    [TestMethod]
    public void FullPath_LeafAndLabel_NameAKeyAndItsHive()
    {
        var key = Key(@"HKLM\SOFTWARE\Microsoft");
        Assert.AreEqual(@"HKLM\SOFTWARE\Microsoft", key.FullPath);
        Assert.AreEqual("Microsoft", key.Leaf);
        Assert.AreEqual("Microsoft", key.Label);

        var hive = RegistryKeyPath.HiveOf(RegistryRoot.ClassesRoot);
        Assert.AreEqual("HKCR", hive.FullPath);
        Assert.AreEqual("", hive.Leaf);
        Assert.AreEqual("HKCR", hive.Label, "a hive is labelled by its token");
    }

    [TestMethod]
    public void Parent_Child_AndSibling_WalkTheTree()
    {
        var key = Key(@"HKCU\Software\Foo");
        Assert.AreEqual(Key(@"HKCU\Software"), key.Parent);
        Assert.AreEqual(Key("HKCU"), key.Parent.Parent);
        Assert.AreEqual(Key("HKCU"), Key("HKCU").Parent, "the hive is its own parent");

        Assert.AreEqual(Key(@"HKCU\Software\Foo\Bar\Baz"), key.Child(@"Bar\Baz"));
        Assert.AreEqual(Key(@"HKCU\Software"), Key("HKCU").Child("Software"));
        Assert.AreEqual(Key(@"HKCU\Software\Renamed"), key.Sibling("Renamed"));
    }

    [TestMethod]
    public void Equality_IsCaseInsensitive_AsTheRegistrysIs()
    {
        Assert.AreEqual(Key(@"HKCU\software\FOO"), Key(@"HKCU\Software\Foo"));
        Assert.AreEqual(Key(@"HKCU\software\FOO").GetHashCode(), Key(@"HKCU\Software\Foo").GetHashCode());
        Assert.AreNotEqual(Key(@"HKCU\Software"), Key(@"HKLM\Software"));
    }

    [TestMethod]
    public void IsAtOrBelow_NeedsTheSameHive_AndAWholeNameAtEachStep()
    {
        var root = Key(@"HKCU\Software");
        Assert.IsTrue(Key(@"HKCU\Software").IsAtOrBelow(root));
        Assert.IsTrue(Key(@"HKCU\SOFTWARE\Foo").IsAtOrBelow(root));
        Assert.IsTrue(Key(@"HKCU\Anything").IsAtOrBelow(Key("HKCU")));

        Assert.IsFalse(Key(@"HKCU\SoftwareX").IsAtOrBelow(root), "a name that only starts the same is not below");
        Assert.IsFalse(Key(@"HKLM\Software\Foo").IsAtOrBelow(root));
        Assert.IsFalse(Key("HKCU").IsAtOrBelow(root));
    }

    [TestMethod]
    public void NamesBelow_AndKeysFrom_StepDownFromAnAncestor()
    {
        var key = Key(@"HKCU\Software\Foo\Bar");

        CollectionAssert.AreEqual(new[] { "Foo", "Bar" }, key.NamesBelow(Key(@"HKCU\Software")).ToArray());
        CollectionAssert.AreEqual(new[] { "Software", "Foo", "Bar" }, key.NamesBelow(Key("HKCU")).ToArray());
        Assert.AreEqual(0, key.NamesBelow(key).Count);
        Assert.AreEqual(0, key.NamesBelow(Key(@"HKCU\Other")).Count, "nothing leads down to a key not below");

        CollectionAssert.AreEqual(
            new[] { @"HKCU\Software", @"HKCU\Software\Foo", @"HKCU\Software\Foo\Bar" },
            key.KeysFrom(Key(@"HKCU\Software")).Select(k => k.FullPath).ToArray());
    }

    [TestMethod]
    public void IsValidName_RefusesEmptyAndPathLikeNames()
    {
        Assert.IsTrue(RegistryKeyPath.IsValidName("New Key #1"));
        Assert.IsFalse(RegistryKeyPath.IsValidName(""));
        Assert.IsFalse(RegistryKeyPath.IsValidName(@"a\b"));
    }
}
