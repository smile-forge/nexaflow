using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace Nexaflow.Media.Pictures;

/// <summary>What a picture's samples are, as its file holds them.</summary>
public enum PictureColours
{
    /// <summary>Shades of grey, of any depth.</summary>
    Grey,

    /// <summary>Eight-bit red, green and blue, and nothing else.</summary>
    Rgb,

    /// <summary>Anything else: transparency, a palette, CMYK, deeper samples.</summary>
    Other,
}
