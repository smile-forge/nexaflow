using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.Processes.Models;

/// <summary>
/// What the Processes pages say about a process in words: a size, the details a copy puts on the clipboard, the question asked
/// before a kill, and the summaries handed to the assistant as the page's context.
/// </summary>
public static class ProcessWords
{
    /// <summary>A byte count as a compact size — <c>1.2 MB</c>; blank for nothing, as an unreadable figure reads.</summary>
    public static string Bytes(long bytes) => bytes <= 0 ? "" : SizeFormatter.FormatBytes(bytes);

    /// <summary>The lines "Copy details" puts on the clipboard for one process.</summary>
    public static string Details(ProcessSample sample)
    {
        var cpu = CpuLoads.Text(sample.CpuPercent);
        var about = sample.Company.Length > 0 ? $"{sample.Description} — {sample.Company}" : sample.Description;
        return Str.Format("Processes.CopyDetails.Format",
            sample.Name, sample.Pid, cpu.Length == 0 ? "0" : cpu,
            Bytes(sample.PrivateBytes), Bytes(sample.WorkingSet), about, sample.Path);
    }

    /// <summary>The title and body of the question asked before killing a process — or it and every process it started.</summary>
    public static (string Title, string Body) KillQuestion(string name, int pid, bool tree) => tree
        ? (Str.Format("Processes.Kill.ConfirmTreeTitleFormat", name), Str.Get("Processes.Kill.ConfirmTreeBody"))
        : (Str.Format("Processes.Kill.ConfirmTitleFormat", name, pid), Str.Get("Processes.Kill.ConfirmBody"));

    /// <summary>The process list's context for the assistant: how many, the gauges, and the top three by CPU and by memory.</summary>
    public static string ListContext(ProcessTree tree, double systemCpuPercent, double memoryLoadPercent)
    {
        var samples = tree.Samples.ToList();
        var topCpu = samples.OrderByDescending(s => s.CpuPercent).Take(3).Select(s => $"{s.Name} ({s.CpuPercent:0.0}%)");
        var topMem = samples.OrderByDescending(s => s.WorkingSet).Take(3).Select(s => $"{s.Name} ({Bytes(s.WorkingSet)})");
        return $"{tree.Count} processes running on {Environment.MachineName}. " +
               $"System CPU {systemCpuPercent:0}%, memory {memoryLoadPercent:0}%. " +
               $"Top CPU: {string.Join(", ", topCpu)}. Top memory: {string.Join(", ", topMem)}. " +
               "Use the process tools to query details / modules / the tree, or to kill or re-prioritise a " +
               "process (mutations may prompt for administrator approval).";
    }

    /// <summary>One process's context for the assistant, from its detail.</summary>
    public static string DetailContext(ProcessDetail d) =>
        $"Process {d.Name} (PID {d.Pid}) — {d.Description}. " +
        $"CPU {d.CpuPercent:0.0}%, private bytes {Bytes(d.PrivateBytes)}, " +
        $"working set {Bytes(d.WorkingSet)}, {d.ThreadCount} threads, " +
        $"{d.HandleCount} handles. Path: {(d.Path.Length > 0 ? d.Path : "—")}. " +
        $"Started {(d.StartTime?.ToString("g") ?? "—")} as {(d.User.Length > 0 ? d.User : "—")}.";
}
