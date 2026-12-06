using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Elevation.Contracts;
using Nexaflow.Features.SystemInfo.Models;
using Nexaflow.Localization;

namespace Nexaflow.Features.SystemInfo.ViewModels;

/// <summary>
/// One row of the Services page: the service, its state in the user's language and as the tone its colour shows, the
/// control buttons it offers, and its startup type as a pick. A pick asks for the change through the page and then shows
/// what the service really is — whether the change was made, declined at the UAC prompt, or failed.
/// </summary>
public sealed partial class ServiceItemViewModel : ObservableObject
{
    private readonly ServicesViewModel _page;

    internal ServiceItemViewModel(ServiceRow row, ServicesViewModel page)
    {
        Row   = row;
        _page = page;
        row.PropertyChanged += OnRowChanged;
    }

    /// <summary>The service this row shows.</summary>
    public ServiceRow Row { get; }

    public string Name        => Row.Name;
    public string DisplayName => Row.DisplayName;
    public string Description => Row.Description;

    /// <summary>The service's invariant state — what the column sorts by.</summary>
    public string Status => Row.Status;

    /// <summary>Its invariant startup type — what the column sorts by.</summary>
    public string StartModeValue => Row.StartMode;

    /// <summary>The state in the user's language.</summary>
    public string StatusLabel => Row.Status switch
    {
        "Running"          => Str.Get("SystemInfo.Services.Status.Running"),
        "Stopped"          => Str.Get("SystemInfo.Services.Status.Stopped"),
        "Paused"           => Str.Get("SystemInfo.Services.Status.Paused"),
        "Start Pending"    => Str.Get("SystemInfo.Services.Status.StartPending"),
        "Stop Pending"     => Str.Get("SystemInfo.Services.Status.StopPending"),
        "Continue Pending" => Str.Get("SystemInfo.Services.Status.ContinuePending"),
        "Pause Pending"    => Str.Get("SystemInfo.Services.Status.PausePending"),
        "Unknown"          => Str.Get("SystemInfo.Unknown"),
        var other          => other,
    };

    /// <summary>Running: the healthy tone.</summary>
    public bool IsRunning => Row.Status == "Running";

    /// <summary>Paused, or on its way between states: the tone that asks for attention.</summary>
    public bool IsInTransition => Row.Status is "Paused" or "Start Pending" or "Stop Pending" or "Continue Pending" or "Pause Pending";

    /// <summary>Stopped: the quiet tone.</summary>
    public bool IsStopped => Row.Status == "Stopped";

    /// <summary>The startup types a row offers to change to.</summary>
    public IReadOnlyList<StartModeOption> StartModes => _page.StartModes;

    /// <summary>
    /// The service's startup type, as one of <see cref="StartModes"/>; none for one it cannot be set to (Boot, System).
    /// Setting another asks the page to change it; the pick then shows the service's real type again.
    /// </summary>
    public StartModeOption? StartMode
    {
        get => _page.StartModes.FirstOrDefault(o => o.Mode == Row.StartMode);
        set
        {
            if (value is null || value.Mode == Row.StartMode) return;
            _ = ChangeStartModeAsync(value.Mode);
        }
    }

    private async Task ChangeStartModeAsync(string mode)
    {
        await _page.SetStartModeAsync(Row, mode);

        // Declined or failed, the service kept its type and the row raised nothing: show the type it has.
        OnPropertyChanged(nameof(StartMode));
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private Task Start() => _page.ControlAsync(Row, ElevatedOps.ServiceStart);

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task Stop() => _page.ControlAsync(Row, ElevatedOps.ServiceStop);

    [RelayCommand(CanExecute = nameof(CanStop))]
    private Task Restart() => _page.ControlAsync(Row, ElevatedOps.ServiceRestart);

    [RelayCommand(CanExecute = nameof(CanPause))]
    private Task Pause() => _page.ControlAsync(Row, ElevatedOps.ServicePause);

    [RelayCommand(CanExecute = nameof(CanResume))]
    private Task Resume() => _page.ControlAsync(Row, ElevatedOps.ServiceContinue);

    private bool CanStart()  => Row.CanStart;
    private bool CanStop()   => Row.CanStop;
    private bool CanPause()  => Row.CanPause;
    private bool CanResume() => Row.CanResume;

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ServiceRow.Status))
        {
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(StatusLabel));
            OnPropertyChanged(nameof(IsRunning));
            OnPropertyChanged(nameof(IsInTransition));
            OnPropertyChanged(nameof(IsStopped));
            StartCommand.NotifyCanExecuteChanged();
            StopCommand.NotifyCanExecuteChanged();
            RestartCommand.NotifyCanExecuteChanged();
            PauseCommand.NotifyCanExecuteChanged();
            ResumeCommand.NotifyCanExecuteChanged();
        }
        else if (e.PropertyName == nameof(ServiceRow.StartMode))
        {
            OnPropertyChanged(nameof(StartModeValue));
            OnPropertyChanged(nameof(StartMode));
        }
    }
}
