using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Nexaflow.IO.Common.Imaging;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>
/// Pictures as Windows reads them for the text surface: any format its imaging component has a codec for, through the machine's picture
/// decoder.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsSurfacePictures(IPictureDecoder decoder) : ISystemPictures
{
    public SystemPicture? Decode(byte[] bytes)
    {
        try
        {
            var decoded = decoder.DecodePremultipliedBgra(bytes);
            return new SystemPicture(decoded.Width, decoded.Height, decoded.Bgra);
        }
        catch (Exception ex) when (ex is InvalidDataException or COMException)
        {
            return null;
        }
    }
}
