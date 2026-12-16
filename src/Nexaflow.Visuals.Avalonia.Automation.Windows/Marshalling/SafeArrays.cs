using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

/// <summary>
/// One-dimensional SAFEARRAYs, made from and read into managed arrays: of <see cref="int"/> (<c>VT_I4</c>), of <see cref="double"/>
/// (<c>VT_R8</c>), or of COM interfaces (<c>VT_UNKNOWN</c>), each element a reference the array owns. The array a caller is given
/// is the caller's to destroy; destroying it releases the interfaces in it.
/// </summary>
internal static unsafe class SafeArrays
{
    /// <summary>A new SAFEARRAY holding <paramref name="items"/>.</summary>
    public static nint Create<T>(T[] items)
    {
        if (typeof(T) == typeof(int)) return Blitted(VarEnum.VT_I4, Unsafe.As<T[], int[]>(ref items));
        if (typeof(T) == typeof(double)) return Blitted(VarEnum.VT_R8, Unsafe.As<T[], double[]>(ref items));

        return Interfaces(items);
    }

    /// <summary>What a SAFEARRAY made by <see cref="Create{T}"/>, or handed in by UI Automation, holds.</summary>
    public static T[] Read<T>(nint array)
    {
        var count = Length(array);
        void* data;
        Marshal.ThrowExceptionForHR(OleAut32.SafeArrayAccessData(array, &data));
        try
        {
            if (typeof(T) == typeof(int))
            {
                var ints = new ReadOnlySpan<int>(data, count).ToArray();
                return Unsafe.As<int[], T[]>(ref ints);
            }

            if (typeof(T) == typeof(double))
            {
                var doubles = new ReadOnlySpan<double>(data, count).ToArray();
                return Unsafe.As<double[], T[]>(ref doubles);
            }

            var items = new T[count];
            for (var i = 0; i < count; i++)
                items[i] = ComInterfaceMarshaller<T>.ConvertToManaged(((void**)data)[i])!;

            return items;
        }
        finally
        {
            OleAut32.SafeArrayUnaccessData(array);
        }
    }

    /// <summary>What a SAFEARRAY of any element type the bridge reads holds — ints, doubles, or the objects behind interfaces.</summary>
    public static Array Read(nint array)
    {
        Marshal.ThrowExceptionForHR(OleAut32.SafeArrayGetVartype(array, out var type));

        return (VarEnum)type switch
        {
            VarEnum.VT_I4 or VarEnum.VT_INT => Read<int>(array),
            VarEnum.VT_R8 => Read<double>(array),
            VarEnum.VT_UNKNOWN => Read<object>(array),
            var other => throw new NotSupportedException($"A SAFEARRAY of {other} is not one UI Automation hands a provider."),
        };
    }

    /// <summary>Destroys <paramref name="array"/>, releasing what it holds.</summary>
    public static void Destroy(nint array)
    {
        if (array != 0) Marshal.ThrowExceptionForHR(OleAut32.SafeArrayDestroy(array));
    }

    private static nint Blitted<TItem>(VarEnum type, TItem[] items) where TItem : unmanaged
    {
        var array = Allocate(type, items.Length);
        void* data;
        Marshal.ThrowExceptionForHR(OleAut32.SafeArrayAccessData(array, &data));
        items.AsSpan().CopyTo(new Span<TItem>(data, items.Length));
        Marshal.ThrowExceptionForHR(OleAut32.SafeArrayUnaccessData(array));

        return array;
    }

    private static nint Interfaces<T>(T[] items)
    {
        var array = Allocate(VarEnum.VT_UNKNOWN, items.Length);
        void* data;
        Marshal.ThrowExceptionForHR(OleAut32.SafeArrayAccessData(array, &data));
        try
        {
            // Each slot takes the reference the marshaller hands out; the array releases it when destroyed.
            for (var i = 0; i < items.Length; i++)
                ((void**)data)[i] = ComInterfaceMarshaller<T>.ConvertToUnmanaged(items[i]);
        }
        catch
        {
            OleAut32.SafeArrayUnaccessData(array);
            OleAut32.SafeArrayDestroy(array);
            throw;
        }

        Marshal.ThrowExceptionForHR(OleAut32.SafeArrayUnaccessData(array));
        return array;
    }

    private static nint Allocate(VarEnum type, int length)
    {
        var array = OleAut32.SafeArrayCreateVector((ushort)type, 0, (uint)length);

        return array != 0 ? array : throw new OutOfMemoryException("No SAFEARRAY could be made.");
    }

    private static int Length(nint array)
    {
        if (OleAut32.SafeArrayGetDim(array) != 1) throw new ArgumentException("UI Automation's arrays have one dimension.", nameof(array));

        Marshal.ThrowExceptionForHR(OleAut32.SafeArrayGetLBound(array, 1, out var lower));
        Marshal.ThrowExceptionForHR(OleAut32.SafeArrayGetUBound(array, 1, out var upper));

        return upper - lower + 1;
    }
}
