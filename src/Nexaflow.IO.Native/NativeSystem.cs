using System.Runtime.Versioning;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Cloud;
using Nexaflow.IO.Common.Colour;
using Nexaflow.IO.Common.Fonts;
using Nexaflow.IO.Common.Hardware;
using Nexaflow.IO.Common.Imaging;
using Nexaflow.IO.Common.Listing;
using Nexaflow.IO.Common.Locations;
using Nexaflow.IO.Common.Shell;
using Nexaflow.IO.Common.Sound;
using Nexaflow.IO.Common.Video;
using Nexaflow.IO.Native.Windows;

namespace Nexaflow.IO.Native;

/// <summary>
/// What this operating system answers that .NET does not, as the interfaces <c>Nexaflow.IO.Common</c> defines — one per
/// process, made by <see cref="ForThisMachine"/>. Each part is implemented in the folder of its OS (<c>Windows/</c>); another OS
/// is a folder beside it implementing every part, and a branch in <see cref="ForThisMachine"/>. What reads these is handed
/// them — the session by the composition root, a feature by its constructor — except IO.Common's process-wide parts, which
/// <see cref="Bind"/> hands theirs.
/// </summary>
/// <param name="Listing">A real folder's rows.</param>
/// <param name="FileTypes">The name of a kind of file, as the file manager's Type column shows it.</param>
/// <param name="ShellIcons">The shell's icons for kinds of file, and for files and folders that draw their own.</param>
/// <param name="ResourceIcons">Icons kept in a file's resources.</param>
/// <param name="CloudStatuses">A sync provider's word on a file.</param>
/// <param name="Secrets">Where the user's secrets are kept for the user alone.</param>
/// <param name="Protector">Seals a secret the configuration writes to disk, to this user.</param>
/// <param name="ComputeHardware">The adapters a model could run on.</param>
/// <param name="Pictures">Pictures decoded to pixels by the OS's own codecs.</param>
/// <param name="SerialPorts">The serial ports this machine has.</param>
/// <param name="FolderChanges">Changes in folders as the file manager hears of them.</param>
/// <param name="KnownFolders">Where the user's known folders are.</param>
/// <param name="DesktopWindows">The other applications' windows open on the desktop.</param>
/// <param name="LoginStartup">Whether the app starts when the user signs in.</param>
/// <param name="Colour">The colour engine a document's ICC profiles are drawn through, and the profiles installed with the system.</param>
/// <param name="Sound">The speakers and microphones sound is played to and recorded from.</param>
/// <param name="SoundDecoder">Sound files decoded by the OS's own codecs.</param>
/// <param name="Video">Clips encoded as MP4 by the OS's own encoders.</param>
public sealed record NativeSystem(
    IDirectoryLister Listing,
    IFileTypeNames FileTypes,
    IShellIconSource ShellIcons,
    IShellResourceIconSource ResourceIcons,
    ICloudStatusSource CloudStatuses,
    ISecretStore Secrets,
    ISecretProtector Protector,
    IComputeHardware ComputeHardware,
    IPictureDecoder Pictures,
    ISerialPorts SerialPorts,
    IFolderChangeNotices FolderChanges,
    IKnownFolders KnownFolders,
    IDesktopWindowList DesktopWindows,
    ILoginStartup LoginStartup,
    IColourEngine Colour,
    ISoundDevices Sound,
    ISoundDecoder SoundDecoder,
    IMp4Encoder Video,
    IProgramFonts ProgramFonts)
{
    /// <summary>The OS this process runs on, as its folder implements it.</summary>
    public static NativeSystem ForThisMachine()
        => OperatingSystem.IsWindows()
            ? ForWindows()
            : throw new PlatformNotSupportedException(
                $"Nexaflow.IO.Native implements Windows only; {Environment.OSVersion} needs a folder of its own beside Windows/.");

    [SupportedOSPlatform("windows")]
    private static NativeSystem ForWindows()
    {
        var shell = new SystemShellIconSource();
        return new(new DirectoryListing(), new ShellFileTypes(), shell, shell, new ProviderCloudStatusSource(), new CredentialManagerStore(), new DpapiSecretProtector(),
                   new Windows.ComputeHardware(), new PictureDecoder(), new SerialPortCatalog(), new ShellChangeNotices(),
                                      new ShellKnownFolders(), new DesktopWindowList(), new RunKeyLoginStartup(), new MscmsColourEngine(),
                                      new WasapiSoundDevices(), new MediaFoundationSoundDecoder(), new MediaFoundationMp4Encoder(), new OfficeCloudFonts());
    }

    /// <summary>
    /// Hands IO.Common's process-wide parts — the file system's listing, the shell's type names, icons and sync statuses, the
    /// known folders and the colour engine —
    /// what they read (<see cref="NativeBinding"/>). Made once, as the process starts.
    /// </summary>
    public void Bind() => NativeBinding.Bind(Listing, FileTypes, ShellIcons, ResourceIcons, CloudStatuses, KnownFolders, Colour);
}
