using Nexaflow.IO.Native;
using Nexaflow.IO.Common;
using Nexaflow.Features.Compressed.Handlers;
using Nexaflow.Media.Audio;
using Nexaflow.Features.Images.Services;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Features;

/// <summary>
/// What the viewer, editor and player suite runs in, set up once. MSTest honours <c>[AssemblyInitialize]</c> only in the assembly
/// under test, so the suite keeps this hook of its own.
/// </summary>
[TestClass]
public static class ViewersSuiteSetup
{
    /// <summary>What this OS answers, made once as the app makes it: its speakers, codecs and encoders for the players under test.</summary>
    public static NativeSystem Native { get; private set; } = null!;

    /// <summary>Sound files opened as the app opens them.</summary>
    public static SoundFiles Songs => new(Native.SoundDecoder);

    /// <summary>What a slideshow plays its music and makes its film through, as the Images feature is handed it.</summary>
    public static SlideshowMedia Slideshow => new(Native.Sound, Songs, Native.Video);

    [AssemblyInitialize]
    public static void Init(TestContext _)
    {
        Native = NativeSystem.ForThisMachine();
        Native.Bind();

        // A document is drawn in the fonts Office keeps for it, as the app draws it.
        SystemFaces.Include(Native.ProgramFonts.Files().Select(file => (Func<Stream>)(() => File.OpenRead(file))));
        Localization.EnglishStrings.Use();
        AvaloniaPlatform.Start();

        // As the app's session does: the zip handler is brought in the first time a path has to be read as an archive — a Word or
        // OpenDocument package read where it stands — rather than registered before anything asks for it.
        VirtualFileSystem.Instance.HandlersFrom(static () => VirtualFileSystem.Instance.RegisterHandler(new ZipArchiveHandler()));
    }
}
