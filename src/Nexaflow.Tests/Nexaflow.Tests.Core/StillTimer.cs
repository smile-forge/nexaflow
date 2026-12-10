using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Shell.Models;
using Nexaflow.Shell.Services;
using Nexaflow.Features.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>A timer that never ticks: nothing here waits on one.</summary>
internal sealed class StillTimer(TimeSpan interval) : IUiTimer
{
    public TimeSpan Interval { get; set; } = interval;
    public bool IsRunning { get; private set; }
    public void Start() => IsRunning = true;
    public void Stop() => IsRunning = false;
    public void Restart() => IsRunning = true;
    public void Dispose() => IsRunning = false;
}
