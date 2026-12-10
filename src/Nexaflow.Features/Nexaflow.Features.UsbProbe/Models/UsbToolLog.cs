using System.Collections.ObjectModel;
using System.Globalization;
using Nexaflow.Interaction;

namespace Nexaflow.Features.UsbProbe.Models;

/// <summary>One line of what the device's tools did, for the Diagnostics tab.</summary>
public sealed record UsbToolLogEntry(DateTimeOffset At, string Tool, string Message) : IClipboardText
{
    public string Time => At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);
    public string ClipboardText => $"{Time}\t{Tool}\t{Message}";
}

/// <summary>What a device page's tools did, newest first, keeping the last few hundred lines.</summary>
public sealed class UsbToolLog : ObservableCollection<UsbToolLogEntry>
{
    /// <summary>Lines kept.</summary>
    public const int Length = 500;

    public void Write(DateTimeOffset at, string tool, string message)
    {
        Insert(0, new UsbToolLogEntry(at, tool, message));
        while (Count > Length) RemoveAt(Count - 1);
    }

    /// <summary>Every line kept, oldest first, as the debug details carry them.</summary>
    public IReadOnlyList<string> Lines() => [.. this.Reverse().Select(e => $"{e.At:O} {e.Tool}: {e.Message}")];
}
