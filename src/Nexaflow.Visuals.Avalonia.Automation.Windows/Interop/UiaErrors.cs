using System.Runtime.InteropServices;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>
/// The failures UI Automation knows by number, and the exceptions that carry them back through COM. Every other failure crosses
/// as its exception's own HRESULT — <see cref="InvalidOperationException"/>'s is UI Automation's <c>UIA_E_INVALIDOPERATION</c>,
/// <see cref="ArgumentException"/>'s <c>E_INVALIDARG</c>.
/// </summary>
internal static class UiaErrors
{
    /// <summary><c>UIA_E_ELEMENTNOTENABLED</c>: the element cannot be used while it is disabled.</summary>
    public const int ElementNotEnabled = unchecked((int)0x80040200);

    /// <summary><c>UIA_E_ELEMENTNOTAVAILABLE</c>: the element is no longer there.</summary>
    public const int ElementNotAvailable = unchecked((int)0x80040201);

    /// <summary>The element asked about has left its window, or the window has closed.</summary>
    public static COMException ElementGone() => new("The element is no longer in its window.", ElementNotAvailable);

    /// <summary>The element is disabled, so cannot do what it was asked.</summary>
    public static COMException NotEnabled(string message) => new(message, ElementNotEnabled);
}
