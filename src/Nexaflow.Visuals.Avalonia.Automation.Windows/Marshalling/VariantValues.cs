using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;
using Nexaflow.Visuals.Avalonia.Automation.Text;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

/// <summary>
/// The values UI Automation reads and writes in VARIANTs, and the managed forms the bridge gives them: nothing (<c>VT_EMPTY</c>),
/// <see cref="bool"/>, <see cref="int"/> (and any enum, by its number), <see cref="double"/>, <see cref="string"/>, arrays of
/// <see cref="int"/> and <see cref="double"/>, providers and arrays of them, a text range, and the reserved "not supported" and
/// "mixed" values (<see cref="TextAttributeValue"/>). Anything else is refused rather than sent as something it is not.
/// </summary>
internal static class VariantValues
{
    /// <summary>A VARIANT owning its copy of <paramref name="value"/>.</summary>
    public static unsafe ComVariant Create(object? value) => value switch
    {
        null => default,
        bool flag => ComVariant.Create(flag),
        int number => ComVariant.Create(number),
        double number => ComVariant.Create(number),
        string text => ComVariant.Create(text),
        Enum named => ComVariant.Create(Convert.ToInt32(named)),
        int[] numbers => ComVariant.CreateRaw(VarEnum.VT_ARRAY | VarEnum.VT_I4, SafeArrays.Create(numbers)),
        double[] numbers => ComVariant.CreateRaw(VarEnum.VT_ARRAY | VarEnum.VT_R8, SafeArrays.Create(numbers)),
        IRawElementProviderSimple[] providers => ComVariant.CreateRaw(VarEnum.VT_ARRAY | VarEnum.VT_UNKNOWN, SafeArrays.Create(providers)),
        TextAttributeValue reserved => ReservedValues.Carrying(ReferenceEquals(reserved, TextAttributeValue.Mixed) ? ReservedValues.Mixed : ReservedValues.NotSupported),
        IRawElementProviderSimple provider => ComVariant.CreateRaw(VarEnum.VT_UNKNOWN, (nint)ComInterfaceMarshaller<IRawElementProviderSimple>.ConvertToUnmanaged(provider)),
        ITextRangeProvider range => ComVariant.CreateRaw(VarEnum.VT_UNKNOWN, (nint)ComInterfaceMarshaller<ITextRangeProvider>.ConvertToUnmanaged(range)),
        _ => throw new NotSupportedException($"A {value.GetType().Name} has no form UI Automation reads."),
    };

    /// <summary>What <paramref name="variant"/> carries, read without taking it over — it stays its sender's to clear.</summary>
    public static object? Read(ComVariant variant)
    {
        var type = variant.VarType;
        if ((type & VarEnum.VT_ARRAY) != 0) return SafeArrays.Read(variant.GetRawDataRef<nint>());

        return type switch
        {
            VarEnum.VT_EMPTY or VarEnum.VT_NULL => null,
            VarEnum.VT_BOOL => variant.As<bool>(),
            VarEnum.VT_I1 => (int)variant.As<sbyte>(),
            VarEnum.VT_UI1 => (int)variant.As<byte>(),
            VarEnum.VT_I2 => (int)variant.As<short>(),
            VarEnum.VT_UI2 => (int)variant.As<ushort>(),
            VarEnum.VT_I4 or VarEnum.VT_INT => variant.GetRawDataRef<int>(),
            VarEnum.VT_UI4 or VarEnum.VT_UINT => (int)variant.GetRawDataRef<uint>(),
            VarEnum.VT_R4 => (double)variant.As<float>(),
            VarEnum.VT_R8 => variant.As<double>(),
            VarEnum.VT_BSTR => variant.As<string>(),
            VarEnum.VT_UNKNOWN => Unknown(variant.GetRawDataRef<nint>()),
            _ => throw new NotSupportedException($"A VARIANT of {type} is not one UI Automation hands a provider."),
        };
    }

    /// <summary>The object behind an interface: a reserved value, one of the bridge's own, or a wrapper over someone else's.</summary>
    private static unsafe object? Unknown(nint unknown)
    {
        if (unknown == 0) return null;
        if (unknown == ReservedValues.NotSupported) return TextAttributeValue.NotSupported;
        if (unknown == ReservedValues.Mixed) return TextAttributeValue.Mixed;

        // The marshaller the generated providers use, so one of the bridge's own comes back as itself rather than as a wrapper.
        return ComInterfaceMarshaller<object>.ConvertToManaged((void*)unknown);
    }
}
