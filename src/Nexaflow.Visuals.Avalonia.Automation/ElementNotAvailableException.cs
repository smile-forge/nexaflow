

namespace Nexaflow.Visuals.Avalonia.Automation;

/// <summary>
/// What a peer throws when the element it was asked about is no longer there — a link the content has since been laid out again without — so a
/// screen reader is told so as UI Automation says it (<c>UIA_E_ELEMENTNOTAVAILABLE</c>), the way Avalonia's own
/// <see cref="global::Avalonia.Automation.ElementNotEnabledException"/> tells it an element is disabled. Avalonia has no such exception of its own.
/// </summary>
public sealed class ElementNotAvailableException : Exception
{
    public ElementNotAvailableException() : this("The element is no longer there.")
    {
    }

    public ElementNotAvailableException(string message) : base(message) => HResult = ElementNotAvailable;

    /// <summary><c>UIA_E_ELEMENTNOTAVAILABLE</c>, which a Windows bridge's providers hand back through COM as this exception's HRESULT.</summary>
    private const int ElementNotAvailable = unchecked((int)0x80040201);
}
