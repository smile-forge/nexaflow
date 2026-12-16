using Nexaflow.IO.Common.Sound;
using Nexaflow.IO.Common.Video;
using Nexaflow.Media.Audio;

namespace Nexaflow.Features.Images.Services;

/// <summary>
/// What a slideshow plays its music and makes its film through — the OS's speakers, its songs opened as sound, and its video
/// encoders — as the feature is handed them.
/// </summary>
public sealed record SlideshowMedia(ISoundDevices Speakers, SoundFiles Songs, IMp4Encoder Films);
