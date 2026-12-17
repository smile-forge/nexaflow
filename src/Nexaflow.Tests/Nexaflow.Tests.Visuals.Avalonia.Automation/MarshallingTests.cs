using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;
using Nexaflow.Visuals.Avalonia.Automation.Text;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// The values UI Automation's VARIANTs and SAFEARRAYs carry, made and read back by the bridge: each kind in the VARIANT type
/// UI Automation expects, the reserved values by identity, and anything without a UI Automation form refused.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Automation has no node in the product tree")]
public class MarshallingTests
{
    [TestMethod]
    public void EachValue_TakesTheVariantTypeUiAutomationReads()
    {
        Assert.AreEqual(VarEnum.VT_EMPTY, TypeOf(null));
        Assert.AreEqual(VarEnum.VT_BOOL, TypeOf(true));
        Assert.AreEqual(VarEnum.VT_I4, TypeOf(7));
        Assert.AreEqual(VarEnum.VT_I4, TypeOf(DayOfWeek.Friday));
        Assert.AreEqual(VarEnum.VT_R8, TypeOf(1.5));
        Assert.AreEqual(VarEnum.VT_BSTR, TypeOf("words"));
        Assert.AreEqual(VarEnum.VT_ARRAY | VarEnum.VT_I4, TypeOf(new[] { 1, 2 }));
        Assert.AreEqual(VarEnum.VT_ARRAY | VarEnum.VT_R8, TypeOf(new[] { 1.0, 2.0 }));
        Assert.AreEqual(VarEnum.VT_UNKNOWN, TypeOf(TextAttributeValue.NotSupported));
    }

    [TestMethod]
    public void EachValue_ReadsBackAsItWent()
    {
        Assert.IsNull(RoundTrip(null));
        Assert.AreEqual(true, RoundTrip(true));
        Assert.AreEqual(7, RoundTrip(7));
        Assert.AreEqual((int)DayOfWeek.Friday, RoundTrip(DayOfWeek.Friday));
        Assert.AreEqual(1.5, RoundTrip(1.5));
        Assert.AreEqual("words", RoundTrip("words"));
        CollectionAssert.AreEqual(new[] { 3, 1, 2 }, (int[])RoundTrip(new[] { 3, 1, 2 })!);
        CollectionAssert.AreEqual(new[] { 0.5, 2.5 }, (double[])RoundTrip(new[] { 0.5, 2.5 })!);
        CollectionAssert.AreEqual(Array.Empty<int>(), (int[])RoundTrip(Array.Empty<int>())!);
        Assert.AreSame(TextAttributeValue.NotSupported, RoundTrip(TextAttributeValue.NotSupported));
        Assert.AreSame(TextAttributeValue.Mixed, RoundTrip(TextAttributeValue.Mixed));
    }

    [TestMethod]
    public void TheReservedValues_AreUiAutomationsOwn_AndTwo()
    {
        Assert.AreNotEqual(0, ReservedValues.NotSupported);
        Assert.AreNotEqual(0, ReservedValues.Mixed);
        Assert.AreNotEqual(ReservedValues.NotSupported, ReservedValues.Mixed);
    }

    [TestMethod]
    public void AValueWithNoUiAutomationForm_IsRefused() =>
        Assert.ThrowsExactly<NotSupportedException>(() => VariantMarshaller.ConvertToUnmanaged(new Uri("https://example.com")));

    private static VarEnum TypeOf(object? value)
    {
        var variant = VariantMarshaller.ConvertToUnmanaged(value);
        try
        {
            return variant.VarType;
        }
        finally
        {
            VariantMarshaller.Free(variant);
        }
    }

    private static object? RoundTrip(object? value)
    {
        var variant = VariantMarshaller.ConvertToUnmanaged(value);
        try
        {
            return VariantMarshaller.ConvertToManaged(variant);
        }
        finally
        {
            VariantMarshaller.Free(variant);
        }
    }
}
