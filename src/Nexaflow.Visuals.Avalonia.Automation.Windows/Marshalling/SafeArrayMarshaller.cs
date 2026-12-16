using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

/// <summary>
/// A managed array as the SAFEARRAY UI Automation passes — runtime ids, rectangles, providers, ranges. An array handed out is the
/// receiver's to destroy; one handed in stays its sender's.
/// </summary>
[CustomMarshaller(typeof(CustomMarshallerAttribute.GenericPlaceholder[]), MarshalMode.Default, typeof(SafeArrayMarshaller<>))]
internal static class SafeArrayMarshaller<T>
{
    public static nint ConvertToUnmanaged(T[]? managed) => managed is null ? 0 : SafeArrays.Create(managed);

    public static T[]? ConvertToManaged(nint unmanaged) => unmanaged == 0 ? null : SafeArrays.Read<T>(unmanaged);

    public static void Free(nint unmanaged) => SafeArrays.Destroy(unmanaged);
}
