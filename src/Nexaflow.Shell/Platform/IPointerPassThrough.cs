using Avalonia.Controls;

namespace Nexaflow.Shell.Platform;

/// <summary>
/// A top-level window the pointer passes through to the window beneath, as Windows' own tooltips are: what it shows is only said,
/// never pressed, so a press where it stands reaches the control under it.
/// </summary>
public interface IPointerPassThrough
{
    /// <summary>Lets the pointer through <paramref name="topLevel"/> from now on; asked again of the same one, nothing changes.</summary>
    void LetThrough(TopLevel topLevel);
}
