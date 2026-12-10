
namespace Nexaflow.IO.Common.Hardware;

/// <summary>The adapters on this machine a model could run on — GPUs and NPUs — and the CUDA driver, when there is one.</summary>
public interface IComputeHardware
{
    /// <summary>What is fitted now. Reads the hardware each time.</summary>
    ComputeHardwareReport Probe();
}
