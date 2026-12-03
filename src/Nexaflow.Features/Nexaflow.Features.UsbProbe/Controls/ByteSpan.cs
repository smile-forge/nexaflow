using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Nexaflow.Features.UsbProbe.Controls;

/// <summary>A run of bytes in a buffer: where it starts and how many.</summary>
public readonly record struct ByteSpan(int Offset, int Length)
{
    public int End => Offset + Length;
    public bool Contains(int offset) => offset >= Offset && offset < End;
}
