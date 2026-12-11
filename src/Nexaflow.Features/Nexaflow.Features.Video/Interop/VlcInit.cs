using System.IO;
using LibVLCSharp;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Video.Interop;

/// <summary>
/// Loads the libvlc native libraries exactly once per process. <see cref="LibVLCSharp.Core.Initialize()"/>
/// must run before any <see cref="LibVLC"/> is constructed. The <c>VideoLAN.LibVLC.Windows</c> package
/// copies the natives to <c>libvlc\win-x64</c> beside the app; we point Core there explicitly (and fall
/// back to its default probing if the folder isn't where we expect).
/// </summary>
internal static class VlcInit
{
    private static readonly object _gate = new();
    private static bool _initialized;

    [LocalDiskOnly("libVLC, shipped beside the app")]
    public static void EnsureInitialized()
    {
        if (_initialized) return;
        lock (_gate)
        {
            if (_initialized) return;

            var nativeDir = Path.Combine(AppContext.BaseDirectory, "libvlc", "win-x64");
            if (Directory.Exists(nativeDir))
                Core.Initialize(nativeDir);
            else
                Core.Initialize();

            _initialized = true;
        }
    }

    /// <summary>How long libVLC stays loaded after the last video closes: long enough that going on to the next video finds it loaded.</summary>
    private static readonly TimeSpan EngineIdle = TimeSpan.FromMinutes(2);

    /// <summary>
    /// The libVLC instance the videos open at once share, made when the first opens and let go <see cref="EngineIdle"/> after the last
    /// closes. libVLC's instances are meant to be few and long-lived — each loads the engine's modules and starts its threads — and one
    /// made and released for every video brought the app down after a few in a row, a release tearing modules out from under threads still
    /// winding down; kept for the rest of the process, it would hold the engine loaded long after the last video.
    /// </summary>
    public static readonly IdleShared<LibVLC> Engine = new(() =>
    {
        EnsureInitialized();
        return new LibVLC("--no-video-title-show");
    }, EngineIdle);
}
