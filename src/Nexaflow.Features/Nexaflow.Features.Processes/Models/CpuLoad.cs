namespace Nexaflow.Features.Processes.Models;

/// <summary>How hard a process is working the CPU, as the list colours it so the heavy consumers stand out.</summary>
public enum CpuLoad
{
    /// <summary>Below 15% of the machine.</summary>
    Normal,

    /// <summary>15% or more.</summary>
    Busy,

    /// <summary>Half the machine or more.</summary>
    Heavy,
}

public static class CpuLoads
{
    public static CpuLoad Of(double percent) => percent >= 50 ? CpuLoad.Heavy : percent >= 15 ? CpuLoad.Busy : CpuLoad.Normal;

    /// <summary>A CPU percentage as the list shows it: blank below 0.05%, as Process Explorer leaves its quiet idle rows.</summary>
    public static string Text(double percent) => percent < 0.05 ? "" : percent.ToString("0.0");
}
