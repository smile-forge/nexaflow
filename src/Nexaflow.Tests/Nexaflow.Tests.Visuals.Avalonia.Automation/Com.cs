using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Nexaflow.Tests.Visuals.Avalonia.Automation;

/// <summary>
/// A provider reached as UI Automation reaches it: through its COM interface pointer, so a call goes down the vtable the source
/// generator built and every argument and answer crosses as a VARIANT, a SAFEARRAY, a BSTR or an interface pointer. What comes
/// back that is the bridge's own unwraps to the object itself, as UI Automation's handing it back would.
/// </summary>
internal static unsafe class Com
{
    private static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary><paramref name="provider"/>'s <typeparamref name="T"/>, called through COM.</summary>
    public static T Through<T>(object provider) where T : class
    {
        var unknown = (nint)ComInterfaceMarshaller<T>.ConvertToUnmanaged((T)provider);
        try
        {
            return (T)Wrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.UniqueInstance);
        }
        finally
        {
            Marshal.Release(unknown);
        }
    }

    /// <summary>The HRESULT <paramref name="call"/> failed with through COM.</summary>
    public static int FailureOf(Action call)
    {
        try
        {
            call();
        }
        catch (Exception failed)
        {
            return failed.HResult;
        }

        throw new AssertFailedException("The call succeeded.");
    }
}
