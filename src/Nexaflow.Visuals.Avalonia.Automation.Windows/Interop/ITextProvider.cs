using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>UI Automation's <c>ITextProvider</c>: an element whose text is read a range at a time.</summary>
[GeneratedComInterface]
[Guid("3589c92c-63f3-4367-99bb-ada653b77cf2")]
internal partial interface ITextProvider
{
    [return: MarshalUsing(typeof(SafeArrayMarshaller<ITextRangeProvider>))]
    ITextRangeProvider[] GetSelection();

    [return: MarshalUsing(typeof(SafeArrayMarshaller<ITextRangeProvider>))]
    ITextRangeProvider[] GetVisibleRanges();

    ITextRangeProvider RangeFromChild(IRawElementProviderSimple childElement);

    ITextRangeProvider RangeFromPoint(UiaPoint point);

    ITextRangeProvider GetDocumentRange();

    int GetSupportedTextSelection();
}
