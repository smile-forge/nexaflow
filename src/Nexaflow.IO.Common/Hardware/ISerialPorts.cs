
namespace Nexaflow.IO.Common.Hardware;

/// <summary>The serial ports this machine has, as the OS names them.</summary>
public interface ISerialPorts
{
    /// <summary>Every port there is now, without opening any.</summary>
    IReadOnlyList<SerialPortInfo> List();
}
