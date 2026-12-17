using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

/// <summary>A managed value as the VARIANT UI Automation passes a property or attribute value in (<see cref="VariantValues"/>).</summary>
[CustomMarshaller(typeof(object), MarshalMode.Default, typeof(VariantMarshaller))]
internal static unsafe class VariantMarshaller
{
    public static ComVariant ConvertToUnmanaged(object? managed) => VariantValues.Create(managed);

    public static object? ConvertToManaged(ComVariant unmanaged) => VariantValues.Read(unmanaged);

    public static void Free(ComVariant unmanaged) => OleAut32.VariantClear(&unmanaged);
}
