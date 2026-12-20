using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Nexaflow.Icons;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// Where the shell's pictures and cloud files' sync states are asked for by every <see cref="FileIcon"/>, <see cref="ResourceIcon"/>
/// and <see cref="CloudStatusIcon"/> in a part of the app: set on a window and inherited by every control inside it. The app hands
/// in its caches once, as a style on every window (<see cref="OnEveryWindow"/>), so the controls name none of them. A control with
/// nowhere to ask draws its glyph, or what its listing said, and asks no one.
/// </summary>
public static class ShellPictures
{
    /// <summary>Where a file's or a folder's shell icon is asked for.</summary>
    public static readonly AttachedProperty<IShellFileIcons?> FileIconsProperty =
        AvaloniaProperty.RegisterAttached<Control, IShellFileIcons?>("FileIcons", typeof(ShellPictures), inherits: true);

    /// <summary>Where a picture in a file's resources is asked for.</summary>
    public static readonly AttachedProperty<IShellResourceIcons?> ResourceIconsProperty =
        AvaloniaProperty.RegisterAttached<Control, IShellResourceIcons?>("ResourceIcons", typeof(ShellPictures), inherits: true);

    /// <summary>Where a cloud file's sync provider is asked for its word.</summary>
    public static readonly AttachedProperty<IShellCloudStatuses?> CloudStatusesProperty =
        AvaloniaProperty.RegisterAttached<Control, IShellCloudStatuses?>("CloudStatuses", typeof(ShellPictures), inherits: true);

    public static IShellFileIcons? GetFileIcons(Control element) => element.GetValue(FileIconsProperty);

    public static void SetFileIcons(Control element, IShellFileIcons? icons) => element.SetValue(FileIconsProperty, icons);

    public static IShellResourceIcons? GetResourceIcons(Control element) => element.GetValue(ResourceIconsProperty);

    public static void SetResourceIcons(Control element, IShellResourceIcons? icons) => element.SetValue(ResourceIconsProperty, icons);

    public static IShellCloudStatuses? GetCloudStatuses(Control element) => element.GetValue(CloudStatusesProperty);

    public static void SetCloudStatuses(Control element, IShellCloudStatuses? statuses) => element.SetValue(CloudStatusesProperty, statuses);

    /// <summary>
    /// The style that tells every window — and a menu's or a tooltip's own root — where to ask: added to the application's styles
    /// once what the shell's pictures are read from is ready.
    /// </summary>
    public static Style OnEveryWindow(IShellFileIcons fileIcons, IShellResourceIcons resourceIcons, IShellCloudStatuses cloudStatuses) =>
        new(selector => selector.Is<TopLevel>())
        {
            Setters =
            {
                new Setter(FileIconsProperty, fileIcons),
                new Setter(ResourceIconsProperty, resourceIcons),
                new Setter(CloudStatusesProperty, cloudStatuses),
            },
        };
}
