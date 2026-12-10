
namespace Nexaflow.IO.Common.Hardware;

/// <summary>A COM port: its name, what Windows calls the device behind it, and that device's instance id.</summary>
public sealed record SerialPortInfo(string Name, string? Description, string? InstanceId)
{
    /// <summary>"COM5 — USB Serial Device", or the name alone.</summary>
    public string DisplayName => Description is null ? Name : $"{Name} — {Description}";
}
