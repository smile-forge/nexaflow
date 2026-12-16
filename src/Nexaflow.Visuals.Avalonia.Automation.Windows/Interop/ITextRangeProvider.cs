using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Nexaflow.Visuals.Avalonia.Automation.Windows.Marshalling;

namespace Nexaflow.Visuals.Avalonia.Automation.Windows.Interop;

/// <summary>
/// UI Automation's <c>ITextRangeProvider</c>: a stretch of an element's text. Endpoints, units and attributes are UI Automation's
/// numbers, which the text contract's enums share.
/// </summary>
[GeneratedComInterface]
[Guid("5347ad7b-c355-46f8-aff5-909033582f63")]
internal partial interface ITextRangeProvider
{
    ITextRangeProvider Clone();

    [return: MarshalAs(UnmanagedType.Bool)]
    bool Compare(ITextRangeProvider range);

    int CompareEndpoints(int endpoint, ITextRangeProvider targetRange, int targetEndpoint);

    void ExpandToEnclosingUnit(int unit);

    ITextRangeProvider? FindAttribute(int attribute, [MarshalUsing(typeof(VariantMarshaller))] object? value, [MarshalAs(UnmanagedType.Bool)] bool backward);

    ITextRangeProvider? FindText([MarshalAs(UnmanagedType.BStr)] string text, [MarshalAs(UnmanagedType.Bool)] bool backward, [MarshalAs(UnmanagedType.Bool)] bool ignoreCase);

    [return: MarshalUsing(typeof(VariantMarshaller))]
    object? GetAttributeValue(int attribute);

    [return: MarshalUsing(typeof(SafeArrayMarshaller<double>))]
    double[] GetBoundingRectangles();

    IRawElementProviderSimple GetEnclosingElement();

    [return: MarshalAs(UnmanagedType.BStr)]
    string GetText(int maxLength);

    int Move(int unit, int count);

    int MoveEndpointByUnit(int endpoint, int unit, int count);

    void MoveEndpointByRange(int endpoint, ITextRangeProvider targetRange, int targetEndpoint);

    void Select();

    void AddToSelection();

    void RemoveFromSelection();

    void ScrollIntoView([MarshalAs(UnmanagedType.Bool)] bool alignToTop);

    [return: MarshalUsing(typeof(SafeArrayMarshaller<IRawElementProviderSimple>))]
    IRawElementProviderSimple[] GetChildren();
}
