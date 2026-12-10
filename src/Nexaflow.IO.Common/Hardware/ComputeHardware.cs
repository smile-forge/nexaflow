

namespace Nexaflow.IO.Common.Hardware;

public enum ComputeVendor { Nvidia, Amd, Intel, Qualcomm, Microsoft, Other }

/// <summary>One adapter that can run machine-learning work: a GPU, or an NPU (one with no graphics).</summary>
public sealed record ComputeAdapter(
    string Name, ComputeVendor Vendor, long DedicatedMemoryBytes, bool IsIntegrated, bool IsNpu);

/// <summary>What a machine has for local AI: its ML-capable adapters and, on NVIDIA, the CUDA driver.</summary>
public sealed record ComputeHardwareReport(IReadOnlyList<ComputeAdapter> Adapters, Version? CudaDriver)
{
    public IEnumerable<ComputeAdapter> Npus => Adapters.Where(a => a.IsNpu);

    /// <summary>The NVIDIA GPUs with memory of their own: what CUDA runs local models on. An integrated one shares the
    /// machine's memory, and is not one of them.</summary>
    public IEnumerable<ComputeAdapter> NvidiaGpus => Adapters.Where(a => a.Vendor == ComputeVendor.Nvidia && !a.IsIntegrated && !a.IsNpu);
}
