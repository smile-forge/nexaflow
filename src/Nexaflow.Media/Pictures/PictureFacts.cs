using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;

namespace Nexaflow.Media.Pictures;

/// <summary>
/// What a picture file says of itself before its pixels are read: how large its first frame is, whether it is a JPEG, what its
/// samples are, and which way up it is meant to be seen.
/// </summary>
/// <param name="Orientation">Its EXIF orientation, 1 to 8 (<see cref="BgraPicture.Upright"/>); 1 where it states none.</param>
public sealed record PictureFacts(int Width, int Height, bool IsJpeg, PictureColours Colours, int Orientation);
