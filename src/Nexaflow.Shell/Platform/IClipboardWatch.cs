namespace Nexaflow.Shell.Platform;

/// <summary>Says when what the system clipboard holds changes, whichever application changed it. Disposed to stop listening.</summary>
public interface IClipboardWatch : IDisposable
{
    /// <summary>Raised on the UI thread after the clipboard changed.</summary>
    event EventHandler? Changed;
}
