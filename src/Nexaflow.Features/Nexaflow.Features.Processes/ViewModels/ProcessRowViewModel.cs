using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Processes.Models;

namespace Nexaflow.Features.Processes.ViewModels;

/// <summary>
/// One row of the process list: a process's latest figures as the grid shows them, and where it sits in the tree. The durable
/// identity is the <see cref="Pid"/>, so the same instance is kept across refreshes and its figures change in place — which is
/// what keeps the selection and the expansion. Who is whose parent is the page's <see cref="ProcessTree"/>; the actions are the
/// page's, and take the row as their parameter.
/// </summary>
public sealed partial class ProcessRowViewModel(int pid) : ObservableObject
{
    public int Pid { get; } = pid;

    /// <summary>The sample the figures were last read from.</summary>
    public ProcessSample? Sample { get; private set; }

    public string Path => Sample?.Path ?? "";

    [ObservableProperty] private string _name = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CpuText), nameof(IsCpuBusy), nameof(IsCpuHeavy))]
    private double _cpuPercent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PrivateText))]
    private long _privateBytes;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WorkingSetText))]
    private long _workingSet;

    [ObservableProperty] private string _description = "";
    [ObservableProperty] private string _company = "";
    [ObservableProperty] private bool _accessDenied;

    [ObservableProperty] private int _depth;
    [ObservableProperty] private bool _isExpanded;   // the tree starts collapsed — a branch opens on demand
    [ObservableProperty] private bool _hasChildren;

    /// <summary>The CPU figure as shown: blank when the process is idle.</summary>
    public string CpuText => CpuLoads.Text(CpuPercent);

    public bool IsCpuBusy => CpuLoads.Of(CpuPercent) == CpuLoad.Busy;
    public bool IsCpuHeavy => CpuLoads.Of(CpuPercent) == CpuLoad.Heavy;

    public string PrivateText => ProcessWords.Bytes(PrivateBytes);
    public string WorkingSetText => ProcessWords.Bytes(WorkingSet);

    public string PidText => Pid.ToString();

    public void Update(ProcessSample s)
    {
        Sample       = s;
        Name         = s.Name;
        CpuPercent   = s.CpuPercent;
        PrivateBytes = s.PrivateBytes;
        WorkingSet   = s.WorkingSet;
        Description  = s.Description;
        Company      = s.Company;
        AccessDenied = s.AccessDenied;
    }
}
